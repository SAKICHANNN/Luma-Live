#pragma once
#include "core.h"
#include <cstdlib>

namespace luma {
// This is deliberately a narrow MP4 template editor for the observed Find X9 Ultra
// layout. Never infer offsets by searching for tag text in the compressed payload.
struct Atom {
    size_t pos=0, size=0;
    size_t end() const {return pos+size;}
    bool is(View v,const char* t) const {return v.tag(pos+4,t);}
    std::vector<Atom> children(View v,size_t skip=8) const {
        std::vector<Atom> r;
        check(skip<=size,"MP4 容器不完整");
        for(size_t i=pos+skip;i<end();){
            size_t n=v.u32(i);
            if(n==1 && skip==0 && v.tag(i+4,"mdat")){
                check(v.u32(i+8)==0,"视频尺寸超限");
                n=v.u32(i+12);
            }
            check(n>=8 && n<=end()-i && r.size()<64,"MP4 区段或长度异常");
            r.push_back({i,n});
            i+=n;
        }
        return r;
    }
    Atom one(View v,const char *name,size_t skip=8) const {
        Atom r;
        for(auto b:children(v,skip))if(b.is(v,name)){
            check(!r.size,"MP4 存在重复字段");
            r=b;
        }
        check(r.size>0,"缺少必要的实况视频信息");
        return r;
    }
    size_t count(View v,size_t width,size_t prefix=16) const {
        check(size>=prefix && (size-prefix)%width==0 &&
              v.u32(pos+8)==0 && v.u32(pos+prefix-4)==(size-prefix)/width,"视频样本表长度异常");
        return (size-prefix)/width;
    }
};
struct Chunk {size_t start,length,offsetField,first,count;bool video;};
struct Sample {View data;bool key;};
struct Clip {
    View source;
    Atom moov,mdat,lpex,config,sizeTable;
    std::vector<size_t> parents;
    std::vector<Chunk> chunks;
    std::vector<Sample> samples;
    int width=0,height=0,scale=0,duration=0;
    size_t payload=0;
    View hvcc() const {return source.slice(config.pos+8,config.size-8);}
    explicit Clip(View v,bool primary):source(v) {
        auto top=Atom{0,v.n}.children(v,0);
        check(top.size()==4 && top[0].is(v,"ftyp") && v.tag(8,"mp42") &&
              top[1].is(v,"moov") && top[2].is(v,"free") && top[3].is(v,"mdat") &&
              v.u32(top[3].pos)==1 && top[3].size>16,"仅支持已验证的 OPPO 实况视频布局");
        moov=top[1]; mdat=top[3];
        int tracks=0;
        for(auto b:moov.children(v)){
            if(b.is(v,"trak")){readTrack(b);++tracks;}
            else if(b.is(v,"lpex")){
                check(!lpex.size && b.size>8,"OPPO 实况扩展异常");
                lpex=b;
            }else check(b.is(v,"meta") || b.is(v,"mvhd"),"发现未知 MP4 扩展，保留原件");
        }
        check(tracks==(primary?2:1) && primary==(lpex.size>0) && !samples.empty(),"实况音轨或封面扩展缺失");
        std::sort(chunks.begin(),chunks.end(),[](const Chunk& a,const Chunk& b){return a.start<b.start;});
        size_t pos=mdat.pos+16;
        for(const auto &c:chunks){
            check(c.start==pos,"视频数据有空隙或重叠");
            pos+=c.length;
        }
        check(pos==v.n,"视频数据长度异常");
    }
    void readTrack(Atom track){
        auto v=source;
        auto mdia=track.one(v,"mdia"), minf=mdia.one(v,"minf"), stbl=minf.one(v,"stbl");
        auto stsd=stbl.one(v,"stsd"), stts=stbl.one(v,"stts"), stsc=stbl.one(v,"stsc");
        auto stsz=stbl.one(v,"stsz"), co=stbl.one(v,"co64"), handler=mdia.one(v,"hdlr");
        check(stsd.size>=24 && v.u32(stsd.pos+12)==1 && handler.size>=20,"视频轨道信息异常");
        auto entries=stsd.children(v,16);
        check(entries.size()==1,"不支持多种编码混合的视频");
        auto desc=entries[0];
        bool video=desc.is(v,"hvc1");
        check(video?(v.tag(handler.pos+16,"vide") && samples.empty()): (desc.is(v,"mp4a") && v.tag(handler.pos+16,"soun")),"仅支持 HLG HEVC 和 AAC 音轨");
        check(stbl.children(v).size()==(video?6:5),"暂不支持带额外时间表的视频");
        size_t n=stsz.count(v,4,20);
        check(n>0 && n<=(video?300:2048) && v.u32(stsz.pos+12)==0,"视频帧数或样本大小异常");
        size_t times=stts.count(v,8), nc=co.count(v,8), ns=stsc.count(v,12);
        check(times && times<=n && nc && nc<=n && ns && ns<=nc,"视频样本表无效");
        uint64_t total=0,ticks=0;
        for(size_t i=0;i<times;++i){
            uint32_t frames=v.u32(stts.pos+16+8*i), time=v.u32(stts.pos+20+8*i);
            check(frames && frames<=n && time && time<=1000000,"不支持此视频时间表");
            total+=frames;
            ticks+=uint64_t(frames)*time;
        }
        check(total==n,"样本时间表和帧数不一致");
        std::vector<bool> sync(n,false);
        if(video){
            check(desc.size>=86 && desc.children(v,86).size()==2,"视频采样描述不完整");
            auto colr=desc.one(v,"colr",86);
            check(colr.size==19 && v.tag(colr.pos+8,"nclx") && v.u16(colr.pos+12)==9 &&
                  v.u16(colr.pos+14)==18 && v.u16(colr.pos+16)==9 && v.at(colr.pos+18)[0]==0,
                  "仅压缩已验证的 BT.2020 HLG 视频，未转为 SDR");
            width=v.u16(desc.pos+32); height=v.u16(desc.pos+34);
            check(width>=64 && height>=64 && width<=2160 && height<=2160 &&
                  width%2==0 && height%2==0 && width*height<=3000000,"暂不支持此实况分辨率");
            config=desc.one(v,"hvcC",86);
            auto h=hvcc();
            check(h.n>=23 && h.n<=4096 && h.p[0]==1 && (h.p[1]&31)==2 &&
                  (h.p[16]&3)==1 && (h.p[17]&7)==2 && (h.p[18]&7)==2 && (h.p[21]&3)==3 &&
                  h.p[22]==3,"需要 Main 10 视频及完整解码参数");
            size_t cursor=23;
            for(int k=0;k<3;++k){
                check((h.at(cursor)[0]&63)==32+k && h.u16(cursor+1)==1,"HEVC 解码参数异常");
                auto len=h.u16(cursor+3);
                check(len>=3 && (h.at(cursor+5,len)[0]>>1 & 63)==32+k,"HEVC 参数边界异常");
                cursor+=5+len;
            }
            check(cursor==h.n,"HEVC 附加参数暂不支持");
            sizeTable=stsz;
            parents={moov.pos,track.pos,mdia.pos,minf.pos,stbl.pos,stsd.pos,desc.pos};
            auto mdhd=mdia.one(v,"mdhd");
            check(mdhd.size>=32 && v.u32(mdhd.pos+8)==0 && v.u32(mdhd.pos+20)==90000 &&
                  ticks>=1000 && ticks<=900000 && std::llabs(int64_t(ticks)-v.u32(mdhd.pos+24))<=90,
                  "视频时钟异常");
            duration=int(ticks);scale=90000;
            auto ss=stbl.one(v,"stss");
            size_t nkeys=ss.count(v,4);
            check(nkeys && nkeys<=n,"缺少实况关键帧");
            size_t prev=0;
            for(size_t i=0;i<nkeys;++i){
                auto k=v.u32(ss.pos+16+4*i);
                check(k>prev && k<=n,"关键帧顺序异常");
                sync[k-1]=true; prev=k;
            }
            check(sync[0],"缺少首个关键帧");
        }
        size_t first=0,step=0,per=0;
        for(size_t i=0;i<nc;++i){
            if(step<ns && v.u32(stsc.pos+16+12*step)==i+1){
                per=v.u32(stsc.pos+20+12*step);
                check(v.u32(stsc.pos+24+12*step)==1,"视频块编码索引异常");
                ++step;
            }
            check(per && per<=n-first,"视频块映射无效");
            size_t at=co.pos+16+8*i,start=v.u32(at+4),pos=start;
            check(v.u32(at)==0 && pos>=mdat.pos+16 && pos<v.n,"无效的视频数据位置");
            for(size_t k=first;k<first+per;++k){
                size_t len=v.u32(stsz.pos+20+4*k);
                check(len>0 && len<=v.n-pos,"样本越界");
                if(video){
                    auto packet=v.slice(pos,len);
                    check(len>6 && packet.u32(0)==len-4,"检测到未适配的 HEVC 附加单元");
                    int type=(packet.p[4]>>1)&63;
                    check(sync[k]?(type==19||type==20):type==1,"视频帧与关键帧索引不匹配");
                    samples.push_back({packet,sync[k]});
                    payload+=len;
                }
                pos+=len;
            }
            chunks.push_back({start,pos-start,at,first,per,video});
            first+=per;
        }
        check(first==n && step==ns,"视频映射未覆盖全部帧");
    }
    // The only edits are hvcC + its containing sizes, stsz, co64 and mdat.
    // Keeping the entire free atom also retains non-zero camera padding.
    Bytes remux(const Bytes& h,const std::vector<Bytes>& coded) const {
        check(samples.size()==coded.size() && !h.empty(),"输出帧数不一致");
        auto v=source;
        // Chunks were checked to cover the entire mdat. Only hvcC and video
        // samples change length. Do not keep an original-sized reservation
        // alive through the next track, JPEG refinement and JNI transfer.
        check(payload<=v.n && config.size>=8 && config.size<=v.n-payload &&
              h.size()<=INT32_MAX-8,"视频配置长度异常");
        size_t bytes=v.n-payload-config.size+8;
        check(bytes<=INT32_MAX-h.size(),"视频过大");
        bytes+=h.size();
        for(const auto& packet:coded){
            check(packet.size()<=INT32_MAX-bytes,"视频输出长度越界");
            bytes+=packet.size();
        }
        int delta=int(h.size()+8)-int(config.size);
        Bytes out;
        out.reserve(bytes);
        auto put=[&](size_t i,size_t val){
            check(i+4<=out.size() && val<=0xffffffffu,"重新封装时字段越界");
            for(int k=3;k>=0;--k){out[i+k]=uint8_t(val);val>>=8;}
        };
        auto move=[&](size_t i){return i<config.pos?i:size_t(int64_t(i)+delta);};
        out.insert(out.end(),v.p,v.p+config.pos+8);
        out.insert(out.end(),h.begin(),h.end());
        out.insert(out.end(),v.p+config.end(),v.p+mdat.pos+16);
        put(config.pos,h.size()+8);
        for(size_t a:parents)put(a,int(v.u32(a))+delta);
        for(auto& c:chunks){
            put(move(c.offsetField+4),out.size());
            if(c.video){
                for(size_t i=c.first;i<c.first+c.count;++i){
                    put(move(sizeTable.pos+20+4*i),coded[i].size());
                    out.insert(out.end(),coded[i].begin(),coded[i].end());
                }
            }else out.insert(out.end(),v.p+c.start,v.p+c.start+c.length);
        }
        check(out.size()==bytes,"视频封装长度不符");
        put(move(mdat.pos+12),out.size()-move(mdat.pos));
        Clip after(view(out),lpex.size>0);
        check(after.samples.size()==samples.size() && after.duration==duration && after.chunks.size()==chunks.size(),"封装时间表变化");
        for(size_t i=0;i<chunks.size();++i) if(!chunks[i].video){
            const auto& a=chunks[i];const auto& b=after.chunks[i];
            check(!b.video && b.length==a.length && !memcmp(v.p+a.start,out.data()+b.start,a.length),"声音校验失败");
        }
        if(lpex.size) check(after.lpex.size==lpex.size && !memcmp(v.p+lpex.pos,out.data()+after.lpex.pos,lpex.size),"封面或防抖数据变化");
        return out;
    }
};
}
