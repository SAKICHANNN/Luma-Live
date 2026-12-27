// Offline ARM64 CPU check. Link against the NDK Android static libraries used
// by the APK, then run the resulting ELF using user-mode AArch64 emulation.
#include "core.h"
#include <cstdio>
int main(){
    constexpr int fields=6+luma::Options::count;
    int spec[fields];
    if(std::fread(spec,sizeof(int),fields,stdin)!=fields || spec[0]<256 || spec[0]>80000000)return 2;
    luma::Bytes original(spec[0]);
    if(std::fread(original.data(),1,original.size(),stdin)!=original.size())return 3;
    try {
        auto answer=luma::encode(luma::view(original),spec+1,luma::Options::read(spec+6),[](int,int){});
        int count[2]={0,0};
        for(int i=2;i<=3;i++)if(spec[1+i]){
            size_t offset=i==2?spec[1]+spec[2]:spec[5];
            auto clip=answer.changed[i].empty()?luma::view(original).slice(offset,spec[i+1]):luma::view(answer.changed[i]);
            luma::preview(clip,i==2,[&](const int32_t* p,int w,int h,int angle,int ts,int total){
                luma::check(p && w>0 && h>0 && (angle%90)==0 && ts>=0 && total>=ts,"invalid monitor output");
                ++count[i-2];
            });
            luma::check(count[i-2]==answer.stats[i],"monitor frames");
        }
        fwrite(answer.stats.data(),sizeof(int),answer.stats.size(),stdout);
        for(auto& p:answer.changed){
            int size=int(p.size());
            fwrite(&size,sizeof(int),1,stdout);
            if(size)fwrite(p.data(),1,p.size(),stdout);
        }
    } catch(const std::exception &e){
        fprintf(stderr,"%s\n",e.what());return 4;
    }
    return 0;
}
