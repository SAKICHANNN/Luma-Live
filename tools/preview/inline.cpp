// Windows x64, no console and no rendering APIs. A single validated OLive main MP4
// arrives through stdin. stdout contains one complete LMP1 stream or nothing.
// Only FFmpeg avcodec + avutil are loaded, as adjacent shared libraries.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <bit>
#include <cmath>
#include <memory>
#include <string>
#include <string_view>
#include "track.h"
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/mem.h>
#include <libavutil/log.h>
}

namespace {
using namespace luma;
#include "monitor.generated.h"
static_assert(std::endian::native == std::endian::little && sizeof(void*)==8);
constexpr size_t MaxBytes=80'000'000;
constexpr size_t MaxFrames=180,MaxPixels=15'000'000,MaxSamples=160'000;
void require(bool x){if(!x)throw std::invalid_argument("unsupported preview");}

// No PATH, working directory or filename supplied by the input. The caller
// must bind this executable and both DLLs to its verified component inventory.
HMODULE library(const wchar_t* name){
    std::wstring path(32768,L'\0');
    DWORD n=GetModuleFileNameW(nullptr,path.data(),DWORD(path.size()));
    require(n && n<path.size());
    path.resize(n);
    size_t pos=path.rfind(L'\\');
    require(pos!=std::wstring::npos);
    path.resize(pos+1);path+=name;
    HMODULE h=LoadLibraryExW(path.c_str(),nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
    require(h!=nullptr);
    return h;
}
template<typename T>T symbol(HMODULE mod,const char* name){
    auto fn=GetProcAddress(mod,name);
    require(fn!=nullptr);
    return std::bit_cast<T>(fn);
}
struct Api {
    HMODULE util=library(L"avutil-60.dll"),codec=library(L"avcodec-62.dll");
#define FN(module,name) decltype(&::name) name=symbol<decltype(&::name)>(module,#name)
    FN(util,avutil_version);FN(util,av_log_set_level);FN(util,av_frame_alloc);FN(util,av_frame_free);
    FN(util,av_frame_unref);FN(util,av_mallocz);
    FN(codec,avcodec_version);FN(codec,avcodec_find_decoder);FN(codec,avcodec_alloc_context3);
    FN(codec,avcodec_free_context);FN(codec,avcodec_open2);FN(codec,av_packet_alloc);
    FN(codec,av_packet_free);FN(codec,av_packet_unref);FN(codec,av_new_packet);
    FN(codec,avcodec_send_packet);FN(codec,avcodec_receive_frame);
#undef FN
    Api(){
        require(avutil_version()==LIBAVUTIL_VERSION_INT && avcodec_version()==LIBAVCODEC_VERSION_INT);
        av_log_set_level(AV_LOG_QUIET);
    }
    ~Api(){FreeLibrary(codec);FreeLibrary(util);}
};
struct Decode {
    const Api& api;
    AVCodecContext* ctx=nullptr;
    AVPacket* pkt=nullptr;
    AVFrame* frame=nullptr;
    explicit Decode(const Api& a):api(a){}
    ~Decode(){api.av_frame_free(&frame);api.av_packet_free(&pkt);api.avcodec_free_context(&ctx);}
    void open(AVCodecID id,View extra){
        auto codec=api.avcodec_find_decoder(id);
        require(codec && extra.n>0 && extra.n<=4096);
        ctx=api.avcodec_alloc_context3(codec);frame=api.av_frame_alloc();pkt=api.av_packet_alloc();
        require(ctx && frame && pkt);
        ctx->thread_count=1;
        ctx->max_pixels=3'400'000;
        // FFmpeg's AAC decoder requests a working frame of 2048 samples
        // before reporting the actual 1024 LC samples to the caller.
        ctx->max_samples=2048;
        ctx->err_recognition=AV_EF_CAREFUL|AV_EF_EXPLODE;
        ctx->extradata=static_cast<uint8_t*>(api.av_mallocz(extra.n+AV_INPUT_BUFFER_PADDING_SIZE));
        require(ctx->extradata!=nullptr);
        ctx->extradata_size=int(extra.n);
        std::memcpy(ctx->extradata,extra.p,extra.n);
        require(api.avcodec_open2(ctx,codec,nullptr)==0);
    }
    template<typename Visit>void run(const std::vector<Sample>& frames,Visit visit){
        size_t next=0;
        for(size_t i=0;i<=frames.size();++i){
            bool end=i==frames.size();
            if(!end){
                auto s=frames[i];
                require(s.data.n>0 && s.data.n<=16'000'000 && api.av_new_packet(pkt,int(s.data.n))==0);
                std::memcpy(pkt->data,s.data.p,s.data.n);
                pkt->pts=pkt->dts=int64_t(i);
                if(s.key)pkt->flags|=AV_PKT_FLAG_KEY;
            }
            require(api.avcodec_send_packet(ctx,end?nullptr:pkt)==0);
            api.av_packet_unref(pkt);
            for(;;){
                int result=api.avcodec_receive_frame(ctx,frame);
                if(result==AVERROR_EOF){require(end);break;}
                if(result==AVERROR(EAGAIN)){require(!end);break;}
                require(!result && next<frames.size() && frame->pts==int64_t(next) &&
                        !(frame->flags&AV_FRAME_FLAG_CORRUPT) && !frame->decode_error_flags);
                visit(*frame,next++);
                api.av_frame_unref(frame);
            }
        }
        require(next==frames.size());
    }
};

struct Descriptor {
    View bytes;
    size_t cursor=0;
    View take(unsigned tag){
        require(*bytes.at(cursor++)==tag);
        size_t length=0;
        for(int i=0;i<4;i++){
            uint8_t b=*bytes.at(cursor++);
            length=(length<<7)|(b&127);
            if(!(b&128)){
                View v=bytes.slice(cursor,length);
                cursor+=length;
                return v;
            }
        }
        throw std::invalid_argument("descriptor");
    }
};
View audio_config(View v,Atom desc){
    require(desc.size>=36 && desc.is(v,"mp4a") && v.u16(desc.pos+16)==0 &&
            (v.u16(desc.pos+24)==1 || v.u16(desc.pos+24)==2) &&
            v.u16(desc.pos+26)==16 && v.u32(desc.pos+32)==(16000u<<16));
    Atom es=desc.one(v,"esds",36);
    require(es.size>=16 && es.size<=4096 && !v.u32(es.pos+8));
    auto data=Descriptor{v.slice(es.pos+12,es.size-12)}.take(3);
    require(!(*data.at(2)&0xe0));
    auto config=Descriptor{data,3}.take(4);
    require(*config.at(0)==0x40 && (*config.at(1)>>2)==5);
    auto extra=Descriptor{config,13}.take(5);
    // AAC LC, 16 kHz mono, ordinary 1024-sample frames. Decoder checks
    // the effective output too, including any implicit format extension.
    require(extra.n<=64 && extra.u16(0)==0x1408);
    return extra;
}
uint32_t rotation(View v,Atom track){
    auto tk=track.one(v,"tkhd");
    require(tk.size>=12);
    int version=*v.at(tk.pos+8);
    require(version==0 || version==1);
    size_t off=tk.pos+(version?60:48);
    require(off+36<=tk.end());
    int a=int32_t(v.u32(off)),b=int32_t(v.u32(off+4));
    require((a==0 && (b==65536 || b==-65536)) || (b==0 && (a==65536 || a==-65536)));
    require(!v.u32(off+8) && int32_t(v.u32(off+12))==-b && int32_t(v.u32(off+16))==a &&
            !v.u32(off+20) && v.u32(off+32)==0x40000000u);
    return b==65536?90u:b==-65536?270u:a==-65536?180u:0u;
}
struct Timeline {
    std::vector<uint32_t> times;
    std::vector<Sample> audio;
    View extra{};
    uint32_t samples=0, leading=0, duration=0, angle=0;
    Timeline(const Clip& c,bool secondary){
        auto v=c.source;
        require(c.samples.size()<=MaxFrames);
        bool editedVideo=false;
        for(auto track:c.moov.children(v)){
            if(!track.is(v,"trak"))continue;
            auto md=track.one(v,"mdia");
            auto st=md.one(v,"minf").one(v,"stbl");
            auto stts=st.one(v,"stts");
            auto sz=st.one(v,"stsz");
            bool video=track.pos==c.parents[1];
            require(!secondary || video);
            const size_t count=sz.count(v,4,20);
            // Preserve the original zero-offset clip path. A second exact
            // template has one empty edit followed by the entire AAC track.
            bool edited=false;
            for(auto child:track.children(v))if(child.is(v,"edts")){
                require(!edited && child.children(v).size()==1);
                edited=true;
                auto edit=child.one(v,"elst");
                if(edit.size==28){
                    require(edit.count(v,12)==1 &&
                            v.u32(edit.pos+20)==0 && v.u32(edit.pos+24)==65536);
                }else{
                    require(!video && count<=157 && edit.size==40 && edit.count(v,12)==2);
                    auto movie=c.moov.one(v,"mvhd");
                    auto tk=track.one(v,"tkhd");
                    require(movie.size>=32 && !v.u32(movie.pos+8) && v.u32(movie.pos+20)==10000 &&
                            tk.size>=32 && *v.at(tk.pos+8)==0);
                    uint32_t delay=v.u32(edit.pos+16),span=v.u32(edit.pos+28);
                    require(delay>=44 && delay<=1360 && v.u32(edit.pos+20)==0xffffffffu &&
                            v.u32(edit.pos+24)==65536 && v.u32(edit.pos+32)==0 &&
                            v.u32(edit.pos+36)==65536 && span==640*count &&
                            v.u32(tk.pos+28)==delay+span);
                    leading=(delay*16000u+5000u)/10000u;
                }
            }
            if(video){
                editedVideo=edited;
                require(count==c.samples.size());
                angle=rotation(v,track);
            }else{
                require(count<=157);
                auto desc=st.one(v,"stsd").one(v,"mp4a",16);
                extra=audio_config(v,desc);
                auto mdhd=md.one(v,"mdhd");
                require(mdhd.size>=32 && !v.u32(mdhd.pos+8) && v.u32(mdhd.pos+20)==16000);
                auto declared=v.u32(mdhd.pos+24);
                if(leading){
                    samples=leading+uint32_t(count)*1024;
                    require(declared>=samples-1 && declared<=samples+1);
                }else samples=declared;
                require(samples && samples<=MaxSamples);
                audio.resize(count);
                for(auto chunk:c.chunks)if(!chunk.video){
                    size_t p=chunk.start;
                    for(size_t j=chunk.first;j<chunk.first+chunk.count;j++){
                        require(j<count && !audio[j].data.n);
                        size_t size=v.u32(sz.pos+20+j*4);
                        require(size>0 && size<=8192);
                        audio[j]={v.slice(p,size),true};p+=size;
                    }
                    require(p==chunk.start+chunk.length);
                }
            }
            uint64_t ticks=0;
            size_t number=0;
            for(size_t i=0;i<stts.count(v,8);i++){
                uint32_t n=v.u32(stts.pos+16+i*8),delta=v.u32(stts.pos+20+i*8);
                require(n && n<=count-number && delta);
                for(uint32_t j=0;j<n;j++){
                    if(video){
                        uint32_t ms=uint32_t((ticks+45)/90);
                        require(times.empty()?ms==0:ms>times.back());
                        times.push_back(ms);
                    }else require(delta==1024 || (!leading && number+1==count && delta<1024));
                    ++number;ticks+=delta;
                }
            }
            require(number==count);
            if(video){
                require(ticks<=900000 && ticks==uint64_t(c.duration));
                duration=uint32_t((ticks+45)/90);
                require(!times.empty() && duration>times.back());
            }else require(ticks+leading==samples);
        }
        require(!leading || !editedVideo);
        require(!times.empty() && duration>0);
        if(secondary){
            require(audio.empty() && samples==0 && leading==0);
            return;
        }
        require(!audio.empty() && samples>0);
        duration=std::max(duration,(samples+8u)/16u);
    }
};

struct Output {
    Bytes data;
    size_t cursor=0;
    void put(const void* from,size_t n){
        require(n<=data.size()-cursor);
        std::memcpy(data.data()+cursor,from,n);
        cursor+=n;
    }
    void word(uint32_t n){put(&n,4);}
    void sound(const Api& api,const Timeline& plan){
        Decode d(api);
        d.open(AV_CODEC_ID_AAC,plan.extra);
        // resize() zero-initialized the PCM buffer. Leave the empty edit
        // silent, then emit every declared AAC sample without resampling.
        cursor+=2*size_t(plan.leading);
        size_t remaining=plan.samples-plan.leading;
        d.run(plan.audio,[&](AVFrame& f,size_t){
            require(f.sample_rate==16000 && f.nb_samples==1024 && f.ch_layout.nb_channels==1 &&
                    f.format==AV_SAMPLE_FMT_FLTP && f.data[0] && f.linesize[0]>=4096 && remaining);
            auto samples=reinterpret_cast<const float*>(f.data[0]);
            auto valid=std::min<size_t>(1024,remaining);
            for(size_t i=0;i<valid;i++){
                require(std::isfinite(samples[i]));
                int16_t pcm=int16_t(std::lrintf(std::clamp(samples[i]*32768.f,-32768.f,32767.f)));
                put(&pcm,2);
            }
            remaining-=valid;
        });
        require(!remaining);
    }
    Output(const Clip& clip,const Timeline& plan,const Api& api){
        int step=1;
        while(std::max(clip.width,clip.height)/step>800 ||
              size_t(clip.width/step)*(clip.height/step)*plan.times.size()>MaxPixels)++step;
        int width=clip.width/step,height=clip.height/step;
        require(width>0 && height>0 && plan.times.size()==clip.samples.size());
        data.resize(32+2*plan.samples+plan.times.size()*(4+4*size_t(width)*height));
        put("LMP1",4);word(uint32_t(width));word(uint32_t(height));word(plan.angle);
        word(plan.duration);word(uint32_t(plan.times.size()));word(plan.samples?16000u:0u);word(2*plan.samples);
        if(plan.samples)sound(api,plan);

        const Monitor monitor;
        Decode d(api);
        d.open(AV_CODEC_ID_HEVC,clip.hvcc());
        d.run(clip.samples,[&](AVFrame& f,size_t frame){
            require(bool(f.flags&AV_FRAME_FLAG_KEY)==clip.samples[frame].key &&
                    f.width==clip.width && f.height==clip.height && f.format==AV_PIX_FMT_YUV420P10LE &&
                    f.color_range==AVCOL_RANGE_MPEG && f.color_primaries==AVCOL_PRI_BT2020 &&
                    f.color_trc==AVCOL_TRC_ARIB_STD_B67 && f.colorspace==AVCOL_SPC_BT2020_NCL);
            for(int i=0;i<3;i++)
                require(f.data[i] && f.linesize[i]>=(i?clip.width:2*clip.width) && !(f.linesize[i]&1));
            word(plan.times[frame]);
            for(int y=0;y<height;y++){
                int line=y*step+step/2;
                auto plane=[&](int channel,int row){
                    return reinterpret_cast<const uint16_t*>(f.data[channel]+ptrdiff_t(row)*f.linesize[channel]);
                };
                auto luma=plane(0,line),cb=plane(1,line/2),cr=plane(2,line/2);
                for(int x=0;x<width;x++){
                    int col=x*step+step/2;
                    word(uint32_t(monitor.pixel(luma[col],cb[col/2],cr[col/2])));
                }
            }
        });
        require(cursor==data.size());
    }
};
Bytes input(HANDLE pipe){
    Bytes data;
    std::array<uint8_t,65536> chunk;
    while(true){
        DWORD n=0;
        if(!ReadFile(pipe,chunk.data(),DWORD(chunk.size()),&n,nullptr)){
            require(GetLastError()==ERROR_BROKEN_PIPE);
            break;
        }
        if(!n)break;
        require(n<=MaxBytes-data.size());
        if(data.capacity()<data.size()+n)
            data.reserve(std::min(MaxBytes,std::max(data.size()+n,2*data.capacity())));
        data.insert(data.end(),chunk.begin(),chunk.begin()+n);
        if(data.size()>=12)require(view(data).tag(4,"ftypmp42"));
    }
    require(data.size()>=32);
    return data;
}
void publish(HANDLE pipe,const Bytes& data){
    size_t cursor=0;
    while(cursor<data.size()){
        DWORD n=0,request=DWORD(std::min<size_t>(65536,data.size()-cursor));
        require(WriteFile(pipe,data.data()+cursor,request,&n,nullptr) && n && n<=request);
        cursor+=n;
    }
}
}
int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR args,int){
    int phase=1;
    try{
        const bool secondary=args && std::wstring_view(args)==L"--secondary";
        require(secondary || !args || !*args);
        HANDLE in=GetStdHandle(STD_INPUT_HANDLE),out=GetStdHandle(STD_OUTPUT_HANDLE);
        require(GetFileType(in)==FILE_TYPE_PIPE && GetFileType(out)==FILE_TYPE_PIPE);
        phase=2;
        const auto bytes=input(in);
        phase=3;
        const Clip clip(view(bytes),!secondary);
        phase=4;
        const Timeline plan(clip,secondary);
        phase=5;
        const Api api;
        phase=6;
        const Output result(clip,plan,api);
        phase=7;
        publish(out,result.data);
        return 0;
    }catch(...){return phase;}
}
