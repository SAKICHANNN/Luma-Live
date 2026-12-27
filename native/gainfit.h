#pragma once
// Experimental half-resolution RGB gain-map reduction for the verified
// P3/zero-offset/linear-log-gain camera profile. All coordinates are pixel
// centres. No output is emitted unless this exact model is recognized.
#include "core.h"
#include <cmath>
#include <cstdio>
extern "C" {
#include <jpeglib.h>
#include <libavutil/mem.h>
#include <libavutil/sha.h>
}

namespace luma::hdrfit {
inline bool fingerprint(View v,const char* expected) {
    auto ctx=av_sha_alloc();
    check(ctx!=nullptr,"无法检查 HDR 参数");
    uint8_t digest[32];
    int rc=av_sha_init(ctx,256);
    if(!rc){av_sha_update(ctx,v.p,v.n);av_sha_final(ctx,digest);}
    av_free(ctx);
    check(rc==0,"HDR 参数校验不可用");
    constexpr char hex[]="0123456789abcdef";
    for(int k=0;k<32;k++)
        if(hex[digest[k]>>4]!=expected[2*k] || hex[digest[k]&15]!=expected[2*k+1])return false;
    return true;
}

inline bool supported(View photo,View layer){
    // The ICC payload is global to this camera profile. The common gain
    // header also covers its ISO metadata. Neither hash identifies a photo.
    size_t i=2;
    int count=0;
    while((photo.u16(i)&0xfff0)==0xffe0){
        size_t n=photo.u16(i+2);
        check(n>=2,"照片标记无效");
        View data=photo.slice(i+4,n-2);
        if(photo.u16(i)==0xffe2 && data.n>=12 && std::memcmp(data.p,"ICC_PROFILE\0",12)==0){
            if(data.n!=562 || !fingerprint(data,"d0ebfc5bbfab1749053a304e200f0d1403f082603ea1ed7f3ec02d4201ca1e8a"))
                return false;
            count++;
        }
        i+=n+2;
    }
    return count==1 && layer.n>=666 && layer.u16(664)==0xffdb &&
        fingerprint(layer.slice(0,664),"b51de386187a797e72db523e6563604ec4098e2497ad96dc34fe7d13d59f10c3");
}

struct Axis {
    struct Tap { int index; float weight; };
    std::vector<int> offsets;
    std::vector<Tap> taps;
    void make(int n,int m) {
        check(m>=2 && m<=n && n<=8192,"增益图区域无效");
        for(int k=0;k<m;k++){
            offsets.push_back(int(taps.size()));
            int lo=k*n,hi=lo+n;
            for(int j=lo/m;j*m<hi;j++){
                int overlap=std::min(hi,(j+1)*m)-std::max(lo,j*m);
                taps.push_back({j,float(overlap)/n});
            }
        }
        offsets.push_back(int(taps.size()));
    }
};

// At half resolution bilinear reconstruction of coordinate k on the
// primary uses 3/4 of k/2 and 1/4 of its left (even) or right (odd) neighbour.
inline int side(int k,int width){
    return std::clamp(k/2+(k%2?1:-1),0,width-1);
}

struct Pair {float x,y;};
struct Reducer {
    // Three iterations require exactly three rows of context on each side.
    // Store just a stripe, its context, and rolling JPEG scanlines.
    static constexpr int passes=3, stripe=24, rows=stripe+2*passes;
    jpeg_decompress_struct base{};
    jpeg_decompress_struct* map=nullptr;
    Axis x,y;
    int w=0,h=0,gw=0,gh=0,stride=0,full=0;
    int lastLine=-1,nextTarget=0;
    std::vector<JSAMPLE> photo,gain[2];
    std::vector<int> combined;
    std::vector<Pair> line,window,gradient;
    std::vector<float> levels[2];
    float transfer[256],lookup[4081];

    Reducer()=default;
    Reducer(const Reducer&)=delete;
    Reducer& operator=(const Reducer&)=delete;
    ~Reducer(){if(base.mem)jpeg_destroy_decompress(&base);}

    void begin(View original,jpeg_decompress_struct& input,int tw,int th){
        map=&input;
        base.err=input.err;
        jpeg_create_decompress(&base);
        jpeg_mem_src(&base,original.p,original.n);
        check(jpeg_read_header(&base,TRUE)==JPEG_HEADER_OK && base.num_components==3 &&
              base.data_precision==8 && base.jpeg_color_space==JCS_YCbCr &&
              !base.progressive_mode && !base.arith_code,"主图解码参数不支持高光优化");
        base.out_color_space=JCS_RGB;
        check(jpeg_start_decompress(&base) && base.output_components==3 &&
              base.output_width==2*input.output_width && base.output_height==2*input.output_height,
              "主图与增益图的尺寸不匹配");
        w=int(base.output_width);h=int(base.output_height);gw=tw;gh=th;
        x.make(w,2*gw);y.make(h,2*gh);
        check(w<=8192 && h<=8192 && int64_t(w)*h<=27000000,"照片超出高光优化范围");
        stride=3*gw;full=2*stride;
        photo.resize(3*w);combined.resize(3*w/2);
        for(auto& g:gain)g.resize(3*w/2);
        line.resize(full);window.resize(size_t(2*rows)*full);
        gradient.resize(full);
        for(auto& level:levels)level.resize(size_t(rows)*stride);
        for(int i=0;i<256;i++){
            double t=i/255.;
            transfer[i]=float(t<=.04045?t/12.92:std::pow((t+.055)/1.055,2.4));
        }
        for(int i=0;i<=4080;i++)lookup[i]=float(std::exp2(i*(2.30045/4080)));
    }

    void source_line(int row){
        if(lastLine==row)return;
        check(row==int(base.output_scanline),"高光采样行不连续");
        JSAMPROW p=photo.data();
        check(jpeg_read_scanlines(&base,&p,1)==1,"高光优化无法读取主图");
        int c=row/2,n=side(row,h/2);
        while(int(map->output_scanline)<=std::max(c,n)){
            JSAMPROW g=gain[map->output_scanline%2].data();
            check(jpeg_read_scanlines(map,&g,1)==1,"高光优化无法读取增益图");
        }
        // Integer 3:1 weights in both axes. The final sum is in [0,4080].
        for(int i=0;i<3*w/2;i++)combined[i]=3*gain[c%2][i]+gain[n%2][i];
        for(int k=0;k<2*gw;k++){
            Pair sum[3]{};
            for(int j=x.offsets[k];j<x.offsets[k+1];j++){
                const auto tap=x.taps[j];
                int a=3*(tap.index/2),b=3*side(tap.index,w/2);
                for(int t=0;t<3;t++){
                    const float s=transfer[photo[3*tap.index+t]]*tap.weight;
                    sum[t].x+=s;
                    sum[t].y+=s*lookup[3*combined[a+t]+combined[b+t]];
                }
            }
            for(int t=0;t<3;t++)line[3*k+t]=sum[t];
        }
        lastLine=row;
    }

    Pair* target(int row){return window.data()+(row%(2*rows))*full;}

    void target_line(int row){
        Pair* dst=target(row);
        std::fill_n(dst,full,Pair{});
        for(int j=y.offsets[row];j<y.offsets[row+1];j++){
            const auto tap=y.taps[j];source_line(tap.index);
            for(int i=0;i<full;i++){
                dst[i].x+=line[i].x*tap.weight;
                dst[i].y+=line[i].y*tap.weight;
            }
        }
        // The small pedestal stabilizes noisy, dark channels during fitting.
        // It does not alter the gain metadata or the decoder's transfer curve.
        for(int i=0;i<full;i++){
            const float linear=dst[i].y;
            float g=std::log2((linear+.0001f)/(dst[i].x+.0001f))/2.30045f;
            dst[i]={std::clamp(g,0.f,1.f),.15f+std::min(linear,1.f)};
        }
    }

    float* level(int pass,int row){return levels[pass%2].data()+(row%rows)*stride;}

    // One normalized transpose step on the bilinear decoder. In either
    // direction its transpose has weights 1,3,3,1 with edge replication.
    void improve(int pass,int j){
        std::fill(gradient.begin(),gradient.end(),Pair{});
        for(int r=-1;r<=2;r++){
            int py=std::clamp(2*j+r,0,2*gh-1);
            const Pair* truth=target(py);
            const float* a=level(pass,py/2);
            const float* b=level(pass,side(py,gh));
            float wy=(r==0 || r==1)?3.f:1.f;
            for(int i=0;i<2*gw;i++){
                const int k=3*(i/2),near=3*side(i,gw);
                for(int t=0;t<3;t++){
                    int u=3*i+t;
                    float projected=(9*a[k+t]+3*a[near+t]+3*b[k+t]+b[near+t])*(1.f/16);
                    float weight=wy*truth[u].y;
                    gradient[u].x+=(truth[u].x-projected)*weight;
                    gradient[u].y+=weight;
                }
            }
        }
        const float* previous=level(pass,j);
        float* next=level(pass+1,j);
        for(int i=0;i<gw;i++)for(int t=0;t<3;t++){
            int q=6*i+t;
            auto a=gradient[std::max(0,2*i-1)*3+t];
            auto b=gradient[q],c=gradient[q+3];
            auto d=gradient[std::min(2*gw-1,2*i+2)*3+t];
            float delta=(a.x+3*(b.x+c.x)+d.x)/(a.y+3*(b.y+c.y)+d.y);
            next[3*i+t]=std::clamp(previous[3*i+t]+delta,0.f,1.f);
        }
    }

    void block(int start){
        int end=std::min(gh,start+stripe);
        int first=std::max(0,start-passes),last=std::min(gh,end+passes);
        while(nextTarget<2*last){
            target_line(nextTarget);
            ++nextTarget;
        }
        for(int j=first;j<last;j++){
            float* dst=level(0,j);
            const Pair* a=target(2*j);
            const Pair* b=target(2*j+1);
            for(int i=0;i<gw;i++)for(int t=0;t<3;t++){
                int q=6*i+t;
                dst[3*i+t]=(a[q].x+a[q+3].x+b[q].x+b[q+3].x)*.25f;
            }
        }
        for(int pass=0;pass<passes;pass++){
            int halo=passes-1-pass;
            for(int j=std::max(0,start-halo);j<std::min(gh,end+halo);j++)improve(pass,j);
        }
    }

    void scan(int row,JSAMPROW out){
        if(row%stripe==0)block(row);
        const float* v=level(passes,row);
        for(int i=0;i<stride;i++)out[i]=JSAMPLE(v[i]*255.f+.5f);
    }
    void finish(){
        check(base.output_scanline==base.output_height && jpeg_finish_decompress(&base),
              "高光优化没有读取完整主图");
    }
};
}
