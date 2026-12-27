#include "track.h"
#include <cmath>
#include <memory>
#include <string>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/mem.h>
#include <x265.h>
}

namespace luma {
namespace {
struct Decoder {
    AVCodecContext *ctx=nullptr;
    AVFrame *frame=nullptr;
    AVPacket *pkt=nullptr;
    ~Decoder(){
        av_frame_free(&frame); av_packet_free(&pkt); avcodec_free_context(&ctx);
    }
    void run(const Clip& clip,const std::function<void(AVFrame*,int)>& visit){
        const AVCodec *hevc=avcodec_find_decoder(AV_CODEC_ID_HEVC);
        check(hevc,"缺少 HEVC 解码器");
        ctx=avcodec_alloc_context3(hevc);frame=av_frame_alloc();pkt=av_packet_alloc();
        check(ctx&&frame&&pkt,"视频解码内存不足");
        ctx->thread_count=1;
        ctx->err_recognition=AV_EF_CAREFUL|AV_EF_EXPLODE;
        ctx->max_pixels=3400000;
        auto h=clip.hvcc();
        ctx->extradata=static_cast<uint8_t*>(av_mallocz(h.n+AV_INPUT_BUFFER_PADDING_SIZE));
        check(ctx->extradata,"解码参数内存不足");
        ctx->extradata_size=int(h.n);
        memcpy(ctx->extradata,h.p,h.n);
        check(avcodec_open2(ctx,hevc,nullptr)==0,"无法打开 HEVC 解码器");
        int count=0;
        for(size_t i=0;i<=clip.samples.size();++i){
            bool end=i==clip.samples.size();
            if(!end){
                auto sample=clip.samples[i];
                check(av_new_packet(pkt,int(sample.data.n))==0,"视频帧内存不足");
                memcpy(pkt->data,sample.data.p,sample.data.n);
                pkt->pts=pkt->dts=int(i);
                if(sample.key)pkt->flags|=AV_PKT_FLAG_KEY;
            }
            check(avcodec_send_packet(ctx,end?nullptr:pkt)==0,"实况视频无法完整解码，未生成副本");
            av_packet_unref(pkt);
            while(true){
                int r=avcodec_receive_frame(ctx,frame);
                if(r==AVERROR(EAGAIN)||r==AVERROR_EOF)break;
                check(!r && !(frame->flags&AV_FRAME_FLAG_CORRUPT) && !frame->decode_error_flags,
                      "视频参考帧异常，未生成副本");
                check(size_t(count)<clip.samples.size() && frame->pts==count &&
                      bool(frame->flags&AV_FRAME_FLAG_KEY)==clip.samples[count].key,"检测到掉帧、乱序或关键帧变化");
                check(frame->width==clip.width && frame->height==clip.height &&
                      frame->format==AV_PIX_FMT_YUV420P10LE && frame->color_range==AVCOL_RANGE_MPEG &&
                      frame->color_primaries==AVCOL_PRI_BT2020 && frame->color_trc==AVCOL_TRC_ARIB_STD_B67 &&
                      frame->colorspace==AVCOL_SPC_BT2020_NCL,"视频帧未通过 10 位 HLG 校验");
                visit(frame,count++);
                av_frame_unref(frame);
            }
        }
        check(size_t(count)==clip.samples.size(),"解码帧数不完整，未生成副本");
    }
};

struct Encoder {
    x265_param *param=nullptr;
    x265_encoder *encoder=nullptr;
    x265_picture *in=nullptr,*out=nullptr;
    Bytes hvcc;
    std::vector<Bytes> packets;
    ~Encoder(){
        if(encoder)x265_encoder_close(encoder);
        if(param)x265_param_free(param);
        if(in)x265_picture_free(in);
        if(out)x265_picture_free(out);
    }
    void init(const Clip& clip,const Options& opt,int rate){
        const char* presets[]={"superfast","veryfast","fast"};
        param=x265_param_alloc();
        in=x265_picture_alloc();
        out=x265_picture_alloc();
        check(param && in && out && x265_max_bit_depth==10,"需要 10 位 HEVC 编码器");
        auto& p=*param;
        check(x265_param_default_preset(param,presets[opt.speed],nullptr)==0,"视频预设不可用");
        p.logLevel=X265_LOG_ERROR;
        p.sourceWidth=clip.width;p.sourceHeight=clip.height;
        p.internalBitDepth=10; p.internalCsp=X265_CSP_I420;
        p.fpsNum=uint32_t(clip.scale*clip.samples.size());p.fpsDenom=clip.duration;
        p.frameNumThreads=1;
        check(!x265_param_parse(param,"pools",std::to_string(opt.threads).c_str()),"视频线程设置无效");
        p.bRepeatHeaders=0; p.bAnnexB=0; p.bEmitInfoSEI=0; p.bEmitHRDSEI=0;
        p.bEnableAccessUnitDelimiters=0; p.bEnablePsnr=0;p.bEnableSsim=0;
        p.bOpenGOP=0;p.keyframeMin=1;p.keyframeMax=600;p.bframes=0;
        p.lookaheadDepth=std::min(5,int(clip.samples.size())-1);
        p.scenecutThreshold=0; p.bEnableTemporalSubLayers=0;
        p.vui.bEnableVideoSignalTypePresentFlag=1;
        p.vui.bEnableVideoFullRangeFlag=0;
        p.vui.bEnableColorDescriptionPresentFlag=1;
        p.vui.colorPrimaries=9;p.vui.transferCharacteristics=18;p.vui.matrixCoeffs=9;
        if(opt.mode==Options::Quality){
            p.rc.rateControlMode=X265_RC_CRF;
            p.rc.rfConstant=opt.videoQ;
        }else{
            p.rc.rateControlMode=X265_RC_ABR;
            p.rc.bitrate=rate;
            // Limit quantization when a user chooses a small size. Never drop frames.
            p.rc.qpMax=opt.videoQ;
        }
        check(!x265_param_apply_profile(param,"main10"),"Main 10 配置失败");
        encoder=x265_encoder_open(param);
        check(encoder,"无法启动 HEVC 编码器");
        x265_picture_init(param,in);x265_picture_init(param,out);
        x265_nal *units=nullptr; uint32_t n=0;
        check(x265_encoder_headers(encoder,&units,&n)>0 && n==3,"未生成完整 HEVC 参数");
        // hvcC profile_tier_level is extracted from the NEW SPS RBSP. Do not
        // label the new bitstream with the camera encoder's profile constraints.
        hvcc={1, 0,0,0,0,0,0,0,0,0,0,0,0, 0xf0,0,0xfc,0xfd,0xfa,0xfa,0,0,0x0f,3};
        for(unsigned i=0;i<n;++i){
            auto& nal=units[i];
            View b{nal.payload,nal.sizeBytes};
            check(nal.type==32+i && b.n>7 && b.n<=65539 && b.u32(0)==b.n-4,"HEVC 参数不完整");
            if(nal.type==33){
                Bytes rbsp;
                for(size_t k=6;k<b.n;++k){
                    if(k>=8 && b.p[k]==3 && b.p[k-1]==0 && b.p[k-2]==0) continue;
                    rbsp.push_back(b.p[k]);
                }
                check(rbsp.size()>13 && (rbsp[0]&15)==1 && (rbsp[1]&31)==2,"视频未编码为单层 Main 10");
                std::copy(rbsp.begin()+1,rbsp.begin()+13,hvcc.begin()+1);
            }
            size_t size=b.n-4;
            hvcc.insert(hvcc.end(),{uint8_t(128|nal.type),0,1,uint8_t(size>>8),uint8_t(size)});
            hvcc.insert(hvcc.end(),b.p+4,b.p+b.n);
        }
    }
    bool push(AVFrame* frame,int pos,const Clip& clip){
        if(frame){
            for(int i=0;i<3;++i){in->planes[i]=frame->data[i];in->stride[i]=frame->linesize[i];}
            in->pts=pos;in->bitDepth=10;
            in->sliceType=clip.samples[pos].key?X265_TYPE_IDR:X265_TYPE_P;
        }
        x265_nal *nal=nullptr; uint32_t n=0;
        int r=x265_encoder_encode(encoder,&nal,&n,frame?in:nullptr,out);
        check(r>=0,"HEVC 压缩失败");
        if(!r)return false;
        check(r==1 && n==1 && out->pts==int(packets.size()) && packets.size()<clip.samples.size(),
              "压缩后帧顺序异常");
        bool key=clip.samples[packets.size()].key;
        check(key?(nal->type==19||nal->type==20):nal->type==1,"压缩后的关键帧异常");
        packets.emplace_back(nal->payload,nal->payload+nal->sizeBytes);
        return true;
    }
};

void validate(const Clip& clip,int component,const Progress& cb,int begin){
    Decoder().run(clip,[&](AVFrame*,int i){cb(component,begin+(100-begin)*(i+1)/int(clip.samples.size()));});
}
}

Movie fitMovie(View src,int goal,const Options& opt,const Progress& progress,int component) {
    Clip clip(src,component==2);
    Movie result;
    result.frames=int(clip.samples.size());
    bool fixed=opt.mode==Options::Quality;
    if(opt.keep(component) || (!fixed && goal>=int(src.n))){
        validate(clip,component,progress,0);
        return result;
    }
    int overhead=int(src.n-clip.payload);
    int wanted=std::max(24000,goal-overhead);
    int rate=std::clamp(int(std::round(0.008*wanted*clip.scale/clip.duration)),180,64000);
    int bestErr=INT32_MAX;
    for(int pass=0;pass<(fixed?1:2);++pass){
        Bytes bytes;
        {
            Bytes hvcc;
            std::vector<Bytes> packets;
            {
                Encoder e;
                e.init(clip,opt,rate);
                Decoder().run(clip,[&](AVFrame* f,int i){
                    progress(component,pass*43+43*i/result.frames);
                    e.push(f,i,clip);
                });
                while(e.push(nullptr,0,clip))progress(component,pass*43+43);
                // Encoder::push copied each packet. Release the codec's
                // reference planes before allocating the new container.
                hvcc=std::move(e.hvcc);
                packets=std::move(e.packets);
            }
            bytes=clip.remux(hvcc,packets);
        }
        ++result.passes;
        int size=int(bytes.size());
        int deviation=size-goal;
        int err=std::abs(deviation);
        if(opt.mode==Options::Ceiling && deviation>0)err+=deviation;
        if(bytes.size()<src.n && (result.data.empty() || err<bestErr)){
            bestErr=err;
            result.data=std::move(bytes);
        }
        if(fixed || (deviation<=wanted/10 && deviation>=-wanted/5))break;
        double factor=double(wanted)/std::max(1,size-overhead);
        int next=std::clamp(int(rate*std::clamp(std::pow(factor,1.18),0.18,2.5)),180,64000);
        if(next==rate)break;
        rate=next;
    }
    if(!result.data.empty())validate(Clip(view(result.data),component==2),component,progress,86);
    progress(component,100);
    return result;
}
#if defined(__ANDROID__)
// Compatibility display only. These RGB pixels are never fed to either encoder.
// Convert limited range BT.2020 non-constant-luminance Y'CbCr, inverse HLG OETF
// (BT.2100), map luminance to SDR and display using sRGB primaries.
struct Monitor {
    float linear[4097];
    int srgb[4097];
    Monitor(){
        for(int i=0;i<=4096;i++){
            float x=i/4096.f;
            linear[i]=x<=.5f?x*x/3.f:(std::exp((x-.55991073f)/.17883277f)+.28466892f)/12.f;
            srgb[i]=int((x<=.0031308f?12.92f*x:1.055f*std::pow(x,1.f/2.4f)-.055f)*255.f+.5f);
        }
    }
    static int index(float x){return std::clamp(int(x*4096+.5f),0,4096);}
    int32_t pixel(int y,int cb,int cr) const {
        float l=(y-64.f)/876.f,u=(cb-512.f)/896.f,v=(cr-512.f)/896.f;
        float r=linear[index(l+1.4746f*v)];
        float g=linear[index(l-.164553f*u-.571353f*v)];
        float b=linear[index(l+1.8814f*u)];
        float L=.2627f*r+.678f*g+.0593f*b;
        // A bounded display shoulder. This is an approximation for SDR previews.
        float w=7.f/(1+6.f*L);
        int R=srgb[index(w*(1.6605f*r-.5876f*g-.0729f*b))];
        int G=srgb[index(w*(-.1246f*r+1.1329f*g-.0083f*b))];
        int B=srgb[index(w*(-.0182f*r-.1006f*g+1.1188f*b))];
        return int32_t(0xff000000u|(R<<16)|(G<<8)|B);
    }
};
void preview(View source,bool primary,const PreviewFrame& put){
    Clip clip(source,primary);
    auto v=source;
    Atom track{clip.parents[1],v.u32(clip.parents[1])};
    auto mdia=track.one(v,"mdia"),stts=mdia.one(v,"minf").one(v,"stbl").one(v,"stts");
    auto tk=track.one(v,"tkhd");
    size_t matrix=tk.pos+(v.at(tk.pos+8)[0]==1?60:48);
    check(matrix+36<=tk.end(),"缺少视频方向");
    int x=int32_t(v.u32(matrix)),y=int32_t(v.u32(matrix+4));
    int rotation=y==65536?90:y==-65536?270:x==-65536?180:0;
    std::vector<int> times;
    int ticks=0;
    for(size_t i=0;i<stts.count(v,8);i++){
        int count=v.u32(stts.pos+16+8*i),duration=v.u32(stts.pos+20+8*i);
        for(int n=0;n<count;n++){times.push_back((ticks+45)/90);ticks+=duration;}
    }
    // RGB565 cache stays under ~32 MB even for longer clips.
    int step=1;
    while(clip.width/step>800 || size_t(clip.width/step)*(clip.height/step)*times.size()>15000000)++step;
    int width=clip.width/step,height=clip.height/step;
    static const Monitor display;
    std::vector<int32_t> pixels(width*height);
    Decoder().run(clip,[&](AVFrame *f,int frame){
        for(int j=0;j<height;++j){
            int line=j*step+step/2;
            auto plane=[&](int channel,int row){
                return reinterpret_cast<const uint16_t*>(f->data[channel]+row*f->linesize[channel]);
            };
            auto y=plane(0,line),cb=plane(1,line/2),cr=plane(2,line/2);
            for(int k=0;k<width;++k){
                int col=k*step+step/2;
                pixels[j*width+k]=display.pixel(y[col],cb[col/2],cr[col/2]);
            }
        }
        put(pixels.data(),width,height,rotation,times.at(frame),(ticks+45)/90);
    });
}
#endif
}
