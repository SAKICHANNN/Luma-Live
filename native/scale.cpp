#include "core.h"
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <csetjmp>
#include <memory>
extern "C" {
#include <jpeglib.h>
}

#include "gainfit.h"

// Optional, bounded long-edge reduction. The primary is filtered in linear
// light. Gain values are filtered in their encoded domain with a widened tent
// unless the compatible highlight fitting mode is explicitly requested.
// Work by scanline; no second full-resolution RGB or HDR raster is allocated.
namespace luma {
namespace {
struct Trap {
    jpeg_error_mgr callbacks{};
    jmp_buf jump;
};
void fatal(j_common_ptr state){longjmp(reinterpret_cast<Trap*>(state->err)->jump,1);}
void warning(j_common_ptr state,int severity){if(severity<0)fatal(state);}
struct Filter {
    struct Tap {int row;float value;};
    std::vector<int> offsets;
    std::vector<Tap> taps;
    int window=0;
    void build(int src,int dst,bool gain){
        double z=double(src)/dst;
        check(z>=1. && z<=7.,"缩放比例超出支持范围");
        double radius=gain?z:2*z;
        for(int i=0;i<dst;i++){
            double p=(i+.5)*z-.5;
            int lo=std::max(0,int(std::ceil(p-radius))),hi=std::min(src-1,int(std::floor(p+radius)));
            offsets.push_back(int(taps.size()));
            double sum=0.;
            for(int j=lo;j<=hi;j++){
                double x=std::abs(p-j)/z;
                auto sinc=[](double a){
                    if(a<1.e-9)return 1.;
                    a*=3.141592653589793;
                    return std::sin(a)/a;
                };
                double w=gain?std::max(0.,1.-x):sinc(x)*sinc(x/2.);
                taps.push_back({j,float(w)});
                sum+=w;
            }
            check(sum>.05,"照片采样范围无效");
            for(size_t j=offsets.back();j<taps.size();j++)taps[j].value/=float(sum);
            window=std::max(window,hi-lo+1);
        }
        offsets.push_back(int(taps.size()));
    }
};
size_t app(View data){
    check(data.n>=8 && data.u16(0)==0xffd8 && data.u16(data.n-2)==0xffd9,"照片边界无效");
    size_t i=2;
    while((data.u16(i)&0xfff0)==0xffe0){
        auto length=data.u16(i+2);
        check(length>=2,"无效的图像标记");
        i+=length+2;
    }
    check(data.u16(i)==0xffdb,"缺少 JPEG 量化表");
    return i;
}
struct Scale {
    Trap trap{};
    hdrfit::Reducer reducer;
    jpeg_decompress_struct input{};
    jpeg_compress_struct output{};
    unsigned char* bytes=nullptr;
    unsigned long length=0;
    bool writing=false;
    Filter x,y;
    std::vector<JSAMPLE> source,dest;
    std::vector<float> lines,linear,accum;
    float decode[256];
    uint8_t encode[65536];
    ~Scale(){
        // The last successful growth may have replaced bytes even when
        // encoding is cancelled. Finalize only a fully installed mem_dest.
        if(writing)output.dest->term_destination(&output);
        if(input.mem)jpeg_destroy_decompress(&input);
        if(output.mem)jpeg_destroy_compress(&output);
        std::free(bytes);
    }
    void init(int w,int h,int tw,int th,bool gain){
        source.resize(w*3);dest.resize(tw*3);
        linear.resize(w*3);accum.resize(tw*3);
        x.build(w,tw,gain);y.build(h,th,gain);
        lines.resize(y.window*tw*3);
        for(int i=0;i<256;++i){
            double v=i/255.;
            decode[i]=float(gain?v:v<=.04045?v/12.92:std::pow((v+.055)/1.055,2.4));
        }
        for(int i=0;i<65536;++i){
            double v=i/65535.;
            double f=gain?v:v<=.0031308?v*12.92:1.055*std::pow(v,1./2.4)-.055;
            encode[i]=uint8_t(std::clamp(int(f*255.+.5),0,255));
        }
    }
    void row(int stride,int width){
        int index=int(input.output_scanline)%y.window;
        JSAMPROW src=source.data();
        check(jpeg_read_scanlines(&input,&src,1)==1,"缩放时照片解码失败");
        for(size_t j=0;j<source.size();++j)linear[j]=decode[source[j]];
        auto line=lines.data()+index*stride;
        for(int i=0;i<width;++i){
            float a=0,b=0,c=0;
            for(int k=x.offsets[i];k<x.offsets[i+1];++k){
                const auto& tap=x.taps[k];
                const float* c0=linear.data()+3*tap.row;
                a+=c0[0]*tap.value;b+=c0[1]*tap.value;c+=c0[2]*tap.value;
            }
            line[3*i]=a;line[3*i+1]=b;line[3*i+2]=c;
        }
    }
    void run(int tw,int th,int part,const Progress& progress,View reference){
        int w=int(input.image_width),h=int(input.image_height);
        bool fit=reference.n>0;
        if(fit)dest.resize(tw*3);else init(w,h,tw,th,part!=0);
        input.out_color_space=JCS_RGB;
        check(jpeg_start_decompress(&input) && input.output_components==3 &&
              int(input.output_width)==w && int(input.output_height)==h,"照片缩放输入无效");
        if(fit)reducer.begin(reference,input,tw,th);
        jpeg_create_compress(&output);jpeg_mem_dest(&output,&bytes,&length);
        writing=true;
        output.image_width=tw;output.image_height=th;
        output.input_components=3;output.in_color_space=JCS_RGB;
        jpeg_set_defaults(&output);
        for(int i=0;i<3;++i){
            auto& src=input.comp_info[i];
            auto& dst=output.comp_info[i];
            check(src.quant_tbl_no==(i?1:0) && src.h_samp_factor<=2 && src.v_samp_factor<=2,
                  "不支持此图像的缩放采样方式");
            dst.h_samp_factor=src.h_samp_factor;dst.v_samp_factor=src.v_samp_factor;
            dst.component_id=src.component_id;
        }
        // The intermediate is only read for coefficients by the regular rate
        // controller. Never scale a previously compressed preview.
        jpeg_set_quality(&output,100,TRUE);
        output.optimize_coding=TRUE;
        output.write_JFIF_header=FALSE;output.write_Adobe_marker=FALSE;
        jpeg_start_compress(&output,TRUE);
        int stride=tw*3;
        for(int i=0;i<th;++i){
            if(i%64==0)progress(part,i*100/th);
            if(fit)reducer.scan(i,dest.data());
            else{
                int end=y.offsets[i+1];
                while(int(input.output_scanline)<=y.taps[end-1].row)row(stride,tw);
                std::fill(accum.begin(),accum.end(),0.f);
                for(int k=y.offsets[i];k<end;k++){
                    const auto& tap=y.taps[k];
                    const float* p=lines.data()+(tap.row%y.window)*stride;
                    for(int j=0;j<stride;++j)accum[j]+=tap.value*p[j];
                }
                for(int j=0;j<stride;++j)dest[j]=encode[std::clamp(int(accum[j]*65535.f+.5f),0,65535)];
            }
            JSAMPROW dst=dest.data();
            check(jpeg_write_scanlines(&output,&dst,1)==1,"缩放时照片编码失败");
        }
        jpeg_finish_compress(&output);
        writing=false;
        if(fit)reducer.finish();
        check(input.output_scanline==input.output_height && jpeg_finish_decompress(&input),
              "照片缩放不完整");
    }
};
struct Size {int w=0,h=0,tw=0,th=0;};
Bytes scaled(View src,int part,Size& shape,int edge,const Progress& progress,View reference={nullptr,0}){
    size_t head=app(src);
    auto owner=std::make_unique<Scale>();
    auto& s=*owner;
    auto& d=s.input;
    d.err=s.output.err=jpeg_std_error(&s.trap.callbacks);
    s.trap.callbacks.error_exit=fatal;s.trap.callbacks.emit_message=warning;
    if(setjmp(s.trap.jump))throw std::runtime_error("照片无法安全缩放，未生成副本");
    jpeg_create_decompress(&d);
    jpeg_mem_src(&d,src.p,src.n);
    check(jpeg_read_header(&d,TRUE)==JPEG_HEADER_OK && !d.progressive_mode && !d.arith_code &&
          d.data_precision==8 && d.jpeg_color_space==JCS_YCbCr && d.num_components==3 &&
          d.image_width>=16 && d.image_height>=16 && d.image_width<=8192 && d.image_height<=8192 &&
          uint64_t(d.image_width)*d.image_height<=27000000,"不支持此图像的缩放");
    int w=int(d.image_width),h=int(d.image_height);
    if(!part){
        int longest=std::max(w,h);
        if(longest<=edge)return {};
        int bound=edge&~1;
        int tw=2*((w*bound+longest)/(2*longest));
        int th=2*((h*bound+longest)/(2*longest));
        check(tw>=32 && th>=32 && tw<=w && th<=h,"照片过窄，无法安全缩放");
        shape={w,h,tw,th};
    }else{
        check(2*w==shape.w && 2*h==shape.h,"仅支持长宽各为主图一半的增益图同步缩放");
    }
    s.run(shape.tw/(part+1),shape.th/(part+1),part,progress,reference);
    size_t skip=app({s.bytes,s.length});
    check(head+s.length-skip<=80000000,"中间图像过大，未保存");
    Bytes result;
    result.reserve(head+s.length-skip);
    result.insert(result.end(),src.p,src.p+head);
    result.insert(result.end(),s.bytes+skip,s.bytes+s.length);
    return result;
}
}
std::array<Bytes,2> resizePair(View base,View gain,int edge,const Progress& progress,bool fitHighlights){
    std::array<Bytes,2> result;
    Size shape;
    result[0]=scaled(base,0,shape,edge,progress);
    if(!result[0].empty()){
        if(fitHighlights)check(hdrfit::supported(base,gain),"此照片的色彩或 HDR 参数不匹配，请选标准缩放");
        result[1]=scaled(gain,1,shape,edge,progress,fitHighlights?base:View{nullptr,0});
    }
    return result;
}
}
