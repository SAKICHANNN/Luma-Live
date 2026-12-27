#include "core.h"
#include <cmath>
#include <numeric>

namespace luma {
Options Options::read(const int* v) {
    Options o{v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12]};
    check(o.target>=500000 && o.target<=64000000 && o.mode>=0 && o.mode<=2 &&
          o.locked>=0 && o.locked<=15 && o.photoQ>=40 && o.photoQ<=100 &&
          o.gainQ>=40 && o.gainQ<=100 && o.videoQ>=12 && o.videoQ<=51 &&
          o.motion>=10 && o.motion<=90 && o.hdr>=5 && o.hdr<=60 &&
          (o.main==0 || (o.main>=10 && o.main<=95)) && o.speed>=0 && o.speed<=2 &&
          o.threads>=1 && o.threads<=8 && o.adaptive>=0 &&
          (o.adaptive<=3 || ((o.adaptive==5 || o.adaptive==7) &&
           o.mode!=Options::Quality && (o.locked&3)!=3)) &&
          (!(o.adaptive&2) || o.edge>0) &&
          (o.edge==0 || (o.edge>=1280 && o.edge<=8192)),"压缩选项超出范围");
    check(!o.edge || !(o.locked&3),"调整像素尺寸需要解除主图和增益图的原样锁定");
    return o;
}

Result encode(View source,const int* lengths,const Options& opt,const Progress& progress){
    // Offsets are supplied by the OLive reader. A fourth segment may be separated
    // from the main movie by opaque vendor records. Those records stay outside the codec.
    check(source.n<=80000000 && lengths[0]>0 && lengths[1]>0 && lengths[2]>0 &&
          lengths[3]>=0 && lengths[4]>=0,"输入尺寸无效");
    std::array<View,4> parts;
    size_t pos=0;
    int extra=int(source.n);
    for(int i=0;i<4;++i){
        if(i==3){
            check(pos<=size_t(lengths[4]),"副视频位置无效");
            pos=lengths[4];
        }
        parts[i]=source.slice(pos,lengths[i]);
        pos+=lengths[i];
        extra-=lengths[i];
    }
    check(extra>=0 && pos<=source.n,"实况数据长度异常");
    const bool fixed=opt.mode==Options::Quality;
    const double motion=opt.motion/100.,hdr=opt.hdr/100.;
    double main=lengths[3]?(opt.main?opt.main/100.:double(lengths[2])/(lengths[2]+lengths[3])):1.;
    double weights[4]={(1-motion)*(1-hdr),(1-motion)*hdr,motion*main,motion*(1-main)};
    std::array<int,4> goals{};
    int available=opt.target-extra-128;
    for(int i=0;i<4;++i){
        if(!lengths[i] || opt.keep(i)){
            weights[i]=0;
            goals[i]=lengths[i];
            available-=lengths[i];
        }
    }
    if(opt.mode==Options::Ceiling)
        check(available>0,"锁定内容已超过上限。请提高目标或取消部分原样保留");
    // Allocate only to editable segments. When the original is smaller than its
    // share, the spare budget goes to other segments instead of up-encoding.
    for(int pass=0;pass<4;pass++){
        double sum=std::accumulate(weights,weights+4,0.);
        if(sum<=0)break;
        bool overflow=false;
        for(int i=0;i<4;++i)if(weights[i]>0){
            goals[i]=std::max(0,int(std::round(available*weights[i]/sum)));
            if(goals[i]>=lengths[i]){
                goals[i]=lengths[i];available-=lengths[i];weights[i]=0;
                overflow=true;
                break;
            }
        }
        if(!overflow)break;
    }
    // All spatial changes are opt-in. Use the original on-disk lengths to cap
    // allocation and keep the video decoder isolated from the image resampler.
    std::array<Bytes,2> scaled;
    if(opt.edge){
        scaled=resizePair(parts[0],parts[1],opt.edge,progress,(opt.adaptive&2)!=0);
        if(!scaled[0].empty()){
            check(!scaled[1].empty(),"主图和增益图需要同步缩放");
            parts[0]=view(scaled[0]);parts[1]=view(scaled[1]);
        }
    }
    Result r;
    auto size=[&](int i){return r.changed[i].empty()?lengths[i]:int(r.changed[i].size());};
    auto jpeg=[&](int i,int goal,bool exact){
        // A Q100 scaled intermediate can exceed the original component.
        // Even an optional refill must obey the original component limit.
        const int previous=size(i);
        goal=std::min(goal,lengths[i]);
        auto pic=fitJpeg(parts[i],goal,i?opt.gainQ:opt.photoQ,exact,progress,i);
        if(!fixed && !scaled[i].empty() && !r.changed[i].empty() &&
           previous<=goal && (pic.data.empty()?scaled[i].size():pic.data.size())>size_t(goal)){
            // Never discard a fitting result if a JPEG quality step jumps over
            // the new bound. First attempts and explicit quality retain strict checks.
            return;
        }
        if(pic.data.empty() && !scaled[i].empty()){
            check(scaled[i].size()<=size_t(lengths[i]),"缩放后未变小，请减小长边或调整画质");
            pic.data=scaled[i];pic.quality=100;
        }
        r.stats[i]=pic.quality;
        r.changed[i]=std::move(pic.data);
    };
    if(!fixed){
        // Respect JPEG quality floors first. On busy scenes a full-resolution
        // photo can already exceed its allocation, even at the selected floor.
        int excess=0;
        for(int i=0;i<2;++i)if(!opt.keep(i) && goals[i]<lengths[i]){
            jpeg(i,goals[i],true);
            if(size(i)>goals[i]){excess+=size(i)-goals[i];goals[i]=size(i);}
        }
        int pool=(opt.keep(2)?0:goals[2])+(opt.keep(3)?0:goals[3]);
        if(excess>0 && pool>0)for(int i=2;i<4;++i)if(!opt.keep(i))
            goals[i]=int(goals[i]*std::max(0.,1.-double(excess)/pool));
    }
    for(int i=2;i<4;++i)if(lengths[i]){
        progress(i,0);
        Options movieOptions=opt;
        movieOptions.adaptive&=3; // The opt-in refill never changes video settings.
        auto movie=fitMovie(parts[i],goals[i],movieOptions,progress,i);
        r.stats[i]=movie.frames;
        r.stats[i+2]=movie.passes;
        r.changed[i]=std::move(movie.data);
    }
    int remaining=opt.target-extra-128-size(2)-size(3);
    int gainGoal=opt.keep(0)?remaining-lengths[0]:std::min(goals[1],remaining-size(0));
    if(!opt.keep(0) && !opt.keep(1) && remaining>goals[0]+goals[1])
        gainGoal=goals[1]+int((remaining-goals[0]-goals[1])*hdr);
    for(int i:{1,0}){
        int goal=i?gainGoal:remaining-size(1);
        if(opt.keep(i) || (!fixed && goal>=lengths[i]))jpeg(i,lengths[i],false);
        else if(fixed || r.changed[i].empty() || goal>size(i)+2000)jpeg(i,goal,fixed);
    }
    // At most one redistribution if JPEG quality steps left a material gap.
    int slack=remaining-size(0)-size(1);
    if(!fixed && slack>35000 && !opt.keep(1) && size(1)<lengths[1])
        jpeg(1,size(1)+slack,false);
    if(opt.adaptive&4){
        // Include the original-size bound and leave room for the platform writer.
        int budget=std::min(opt.target,int(source.n)-1)-128-extra-size(2)-size(3);
        polishJpegs(parts,scaled,lengths,opt,budget,r,progress);
    }
    for(int i=0;i<2;++i){
        if(!(opt.adaptive&4) && (opt.adaptive&1) && !fixed && !opt.keep(i))
            refineJpeg(parts[i],r.changed[i],r.stats[i],i?opt.gainQ:opt.photoQ,i,progress);
        check(size(i)<=lengths[i],"调整照片后超出原分量大小，请减小长边或调整画质");
    }
    int total=extra;
    for(int i=0;i<4;++i){r.stats[6+i]=size(i);total+=size(i);}
    check(total<int(source.n),"当前选项无法缩小文件，请调整体积、画质或保留选项");
    // The platform writer checks final serialized length including the rebuilt
    // XMP and jxrs index before any bytes become available for export.
    return r;
}
}
