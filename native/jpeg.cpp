#include "core.h"
#include <cstdio>
#include <cstdlib>
#include <csetjmp>
#include <memory>
extern "C" {
#include <jpeglib.h>
}

#include "adaptive.h"

namespace luma {
namespace {
struct Errors {
    jpeg_error_mgr callbacks{};
    jmp_buf trap;
};
void fail(j_common_ptr p) {longjmp(reinterpret_cast<Errors*>(p->err)->trap,1);}
void warning(j_common_ptr p, int level) {if(level<0) fail(p);}

struct Jpeg {
    Errors error{};
    jpeg_decompress_struct d{};
    jpeg_compress_struct c{};
    unsigned char* out=nullptr;
    unsigned long length=0;
    bool writing=false;
    ~Jpeg(){
        // jpeg_mem_dest can grow its buffer before an error. libjpeg-turbo
        // publishes the current pointer only at term_destination, which
        // jpeg_destroy_compress does not call on the abort path.
        if(writing)c.dest->term_destination(&c);
        if(c.mem) jpeg_destroy_compress(&c);
        if(d.mem) jpeg_destroy_decompress(&d);
        std::free(out);
    }
};
// Keep APP segments, including ICC, MPF, EXIF and private metadata, byte-for-byte.
// Only the OLive writer is allowed to change container lengths later.
size_t appEnd(View data) {
    check(data.n>=8 && data.u16(0)==0xffd8 && data.u16(data.n-2)==0xffd9,"JPEG 边界无效");
    size_t i=2;
    while((data.u16(i)&0xfff0)==0xffe0){
        uint16_t len=data.u16(i+2);
        check(len>=2,"JPEG 标记长度无效");
        i+=2+len;
    }
    check(data.u16(i)==0xffdb,"未识别 JPEG 量化表");
    return i;
}
// No RGB round-trip or chroma resampling. Requantize the original DCT coefficients once
// for each candidate. Never make a quantizer finer than the camera's own table.
Bytes requantize(View data,int q,bool verifyOnly,AdaptiveTable* model=nullptr,int budget=0){
    const size_t head=appEnd(data);
    auto state=std::make_unique<Jpeg>();
    auto &s=*state;
    s.d.err=s.c.err=jpeg_std_error(&s.error.callbacks);
    s.error.callbacks.error_exit=fail;
    s.error.callbacks.emit_message=warning;
    if(setjmp(s.error.trap)) throw std::runtime_error("JPEG 数据不完整或无法重新编码");
    jpeg_create_decompress(&s.d);
    jpeg_mem_src(&s.d,data.p,data.n);
    check(jpeg_read_header(&s.d,TRUE)==JPEG_HEADER_OK && !s.d.progressive_mode &&
          !s.d.arith_code && s.d.data_precision==8 && s.d.jpeg_color_space==JCS_YCbCr &&
          s.d.num_components==3 && s.d.image_width>=16 && s.d.image_height>=16 &&
          s.d.image_width<=8192 && s.d.image_height<=8192 &&
          uint64_t(s.d.image_width)*s.d.image_height<=27000000,"照片超出支持的尺寸或色彩格式");
    for(int i=0;i<3;++i){
        auto &comp=s.d.comp_info[i];
        check(comp.h_samp_factor<=2 && comp.v_samp_factor<=2 &&
              comp.quant_tbl_no>=0 && comp.quant_tbl_no<2 &&
              s.d.quant_tbl_ptrs[comp.quant_tbl_no],"不支持此 JPEG 采样格式");
    }
    auto blocks=jpeg_read_coefficients(&s.d);
    check(blocks!=nullptr,"JPEG 解码失败");
    if(verifyOnly){
        check(jpeg_finish_decompress(&s.d),"JPEG 解码未完成");
        return {};
    }
    jpeg_create_compress(&s.c);
    jpeg_mem_dest(&s.c,&s.out,&s.length);
    s.writing=true;
    jpeg_copy_critical_parameters(&s.d,&s.c);
    s.c.optimize_coding=TRUE;
    s.c.write_JFIF_header=FALSE;
    s.c.write_Adobe_marker=FALSE;
    if(q<100) jpeg_set_quality(&s.c,q,TRUE);
    for(int t=0;t<2;++t){
        const auto *orig=s.d.quant_tbl_ptrs[t];
        auto *dest=s.c.quant_tbl_ptrs[t];
        if(!orig || !dest) continue;
        for(size_t k=0;k<DCTSIZE2;++k){
            check(orig->quantval[k]>0 && orig->quantval[k]<=255,"JPEG 量化表无效");
            dest->quantval[k]=std::max(orig->quantval[k],dest->quantval[k]);
        }
    }
    if(model)model->apply(s.d,s.c,blocks,budget);
    if(q<100) for(int i=0;i<3;++i){
        const auto& comp=s.d.comp_info[i];
        auto* old=s.d.quant_tbl_ptrs[comp.quant_tbl_no]->quantval;
        auto* now=s.c.quant_tbl_ptrs[comp.quant_tbl_no]->quantval;
        for(JDIMENSION y=0;y<comp.height_in_blocks;++y){
            auto line=(*s.d.mem->access_virt_barray)(reinterpret_cast<j_common_ptr>(&s.d),blocks[i],y,1,TRUE)[0];
            for(JDIMENSION x=0;x<comp.width_in_blocks;++x){
                auto block=line[x];
                for(int k=0;k<DCTSIZE2;++k){
                    if(block[k] && old[k]!=now[k]){
                        int scaled=int(block[k])*old[k];
                        block[k]=JCOEF((scaled+(scaled>=0?now[k]/2:-int(now[k]/2)))/now[k]);
                    }
                }
            }
        }
    }
    jpeg_write_coefficients(&s.c,blocks);
    jpeg_finish_compress(&s.c);
    s.writing=false;
    check(jpeg_finish_decompress(&s.d),"JPEG 解码未完成");
    auto skip=appEnd({s.out,s.length});
    Bytes result;
    result.reserve(head+s.length-skip);
    result.insert(result.end(),data.p,data.p+head);
    result.insert(result.end(),s.out+skip,s.out+s.length);
    return result;
}
}

namespace {
void refineAt(View original,Bytes& current,int& quality,int floor,int component,
              const Progress& progress,int goal,AdaptiveTable& opt){
    if(goal<=0 || quality<=0 || quality>=100 || floor>=100)return;
    const int head=int(appEnd(original));
    if(goal<=head+512 || goal>=int(original.n))return;
    // Reuse only the per-frequency choices for this same reference and floor.
    // A new byte cap must always start a fresh price search.
    opt.planned=false;opt.scale=1.;opt.anchor=0.;
    Bytes best;
    double previous=0.;
    for(int pass=0;pass<5;++pass){
        progress(component,pass*19);
        // The previous pass already measured this exact candidate. Preserve
        // the callback, byte cap and final verification, skip the duplicate.
        if(pass && opt.repeated(goal-head-350))break;
        Bytes bytes=requantize(original,floor,false,&opt,goal-head-350);
        int size=int(bytes.size());
        if(size<=goal && size>int(best.size()))best=std::move(bytes);
        if(int(best.size())>goal-goal/120 || (pass>0 && previous==opt.anchor))break;
        previous=opt.anchor;
        opt.scale=(size>goal?1.003:1.002)*std::max(1,size-head-350)/std::max(1.,opt.anchor);
    }
    // Preserve the standard result if the new table cannot fit its exact byte cap.
    if(!best.empty()){
        requantize(view(best),100,true);
        current=std::move(best);
        quality=-floor;
    }
    progress(component,100);
}


// Each libjpeg call returns to a live jump target within this reader. Owners,
// scan row storage and user callbacks remain outside every setjmp region.
struct ScanReader {
    Errors error{};
    jpeg_decompress_struct d{};
    JSAMPLE pixels[8192*3];
    ~ScanReader(){if(d.mem)jpeg_destroy_decompress(&d);}
    bool begin(View input){
        d.err=jpeg_std_error(&error.callbacks);
        error.callbacks.error_exit=fail;
        error.callbacks.emit_message=warning;
        if(setjmp(error.trap))throw std::runtime_error("精修时无法读取 JPEG");
        jpeg_create_decompress(&d);
        jpeg_mem_src(&d,input.p,input.n);
        check(jpeg_read_header(&d,TRUE)==JPEG_HEADER_OK && d.data_precision==8 &&
              d.jpeg_color_space==JCS_YCbCr && d.num_components==3 &&
              d.image_width>=16 && d.image_height>=16 && d.image_width<=8192 &&
              d.image_height<=8192 && uint64_t(d.image_width)*d.image_height<=27000000,
              "精修时 JPEG 格式或尺寸异常");
        // Multi-scan input could require a second image-sized coefficient buffer.
        // The original baseline remains available without this optional comparison.
        if(jpeg_has_multiple_scans(&d))return false;
        d.out_color_space=JCS_RGB;
        check(jpeg_start_decompress(&d) && d.output_components==3 &&
              d.output_width==d.image_width && d.output_height==d.image_height,
              "精修时 JPEG 输出尺寸异常");
        return true;
    }
    void read(){
        if(setjmp(error.trap))throw std::runtime_error("精修时 JPEG 扫描失败");
        JSAMPROW line=pixels;
        check(jpeg_read_scanlines(&d,&line,1)==1,"精修时 JPEG 行不完整");
    }
    void finish(){
        if(setjmp(error.trap))throw std::runtime_error("精修时 JPEG 末尾异常");
        check(jpeg_finish_decompress(&d),"精修时 JPEG 解码不完整");
    }
};

bool lowerError(View reference,View baseline,View candidate,int component,const Progress& progress){
    const bool exact=reference.p==candidate.p && reference.n==candidate.n;
    auto readers=std::make_unique<ScanReader[]>(exact?2:3);
    auto& a=readers[0];
    auto& b=readers[1];
    auto& c=readers[exact?0:2];
    if(!a.begin(reference) || !b.begin(baseline) || (!exact && !c.begin(candidate)))return false;
    int w=int(a.d.output_width),h=int(a.d.output_height);
    for(auto* other:{&b,&c})
        check(int(other->d.output_width)==w && int(other->d.output_height)==h,
              "精修图像尺寸不一致");
    uint64_t before=0,after=0;
    for(int y=0;y<h;++y){
        if(y%64==0)progress(component,50+49*y/h);
        a.read();b.read();if(!exact)c.read();
        for(int k=0;k<3*w;++k){
            int x=int(a.pixels[k])-b.pixels[k];
            int z=int(a.pixels[k])-c.pixels[k];
            before+=x*x;
            after+=z*z;
        }
    }
    a.finish();b.finish();if(!exact)c.finish();
    return after<before;
}
}

void refineJpeg(View original,Bytes& current,int& quality,int floor,
                int component,const Progress& progress){
    AdaptiveTable table(component);
    refineAt(original,current,quality,floor,component,progress,int(current.size()),table);
}

void polishJpegs(const std::array<View,4>& reference,std::array<Bytes,2>& scaled,
                 const int* lengths,const Options& options,int budget,Result& result,
                 const Progress& progress){
    auto& data=result.changed;
    auto& q=result.stats;
    auto size=[&](int i){return data[i].empty()?lengths[i]:int(data[i].size());};
    auto room=[&](int i){
        if(options.keep(i) || data[i].empty())return 0;
        return std::max(0,std::min(lengths[i],int(reference[i].n))-size(i));
    };
    const int floors[2]={options.photoQ,options.gainQ};
    // One model per component for this encode only; no retained image pixels.
    std::unique_ptr<AdaptiveTable> tables[2];
    for(int i=0;i<2;++i){
        if(options.keep(i) || data[i].empty())continue;
        tables[i]=std::make_unique<AdaptiveTable>(i);
        refineAt(reference[i],data[i],q[i],floors[i],i,progress,size(i),*tables[i]);
        check(size(i)<=lengths[i],"调整照片后超出原分量大小，请减小长边或调整画质");
    }
    // An existing approximate overshoot stays untouched. The writer remains
    // responsible for the exact serialization limit in strict mode.
    if(budget-size(0)-size(1)<=35000)return;
    for(int i:{1,0}){
        const int slack=budget-size(0)-size(1);
        const int share=int(int64_t(slack)*options.hdr/100);
        const int wish=i?std::max(slack-room(0),share):slack;
        const int add=std::min(wish,room(i));
        if(add<2000)continue;
        progress(i,0);
        int cap=size(i)+add;
        auto from=reference[i];
        const bool exact=size_t(cap)==from.n;
        Bytes next;
        int quality=floors[i];
        if(!exact){
            if(quality>=100)continue;
            auto notify=[&](int part,int percent){progress(part,percent/2);};
            refineAt(from,next,quality,floors[i],i,notify,cap,*tables[i]);
            if(next.empty())continue;
            check(quality==-floors[i] && next.size()<=size_t(cap),"精修分量超出预算");
        }
        const bool accept=lowerError(from,view(data[i]),exact?from:view(next),i,progress);
        progress(i,100); // cancellation is observed before replacing the current result
        if(!accept)continue;
        if(exact){
            quality=scaled[i].empty()?0:100;
            next=std::move(scaled[i]);
        }
        data[i]=std::move(next);
        q[i]=quality;
        check(size(i)<=lengths[i] && size(0)+size(1)<=budget,"精修超出照片预算");
    }
}

Image fitJpeg(View src, int goal, int floor, bool exact,const Progress& progress,int component) {
    Image best;
    if(!exact && goal>=int(src.n)){
        requantize(src,100,true);
        return best;
    }
    int lo=floor,hi=exact?floor:100;
    int passes=0;
    int maxUnder=-1,smallest=int(src.n);
    while(lo<=hi){
        progress(component,std::min(90,++passes*14));
        int mid=(lo+hi+1)/2;
        Bytes bytes=requantize(src,mid,false);
        int size=int(bytes.size());
        bool under=size<=goal;
        if(size<int(src.n) && ((under && mid>maxUnder) || (maxUnder<0 && size<smallest))){
            smallest=size;
            if(under)maxUnder=mid;
            best={std::move(bytes),mid};
        }
        if(exact || (under && goal-size<std::max(2000,goal/100)))break;
        if(under)lo=mid+1; else hi=mid-1;
    }
    if(!best.data.empty()) requantize(view(best.data),100,true);
    progress(component,100);
    return best;
}
}
