#include "core.h"
#include <cstdio>
#include <memory>

#if defined(_WIN32)
#define EXPORT extern "C" __declspec(dllexport)
#else
#define EXPORT extern "C" __attribute__((visibility("default")))
#endif

// Views returned in 'out' stay valid only until luma_free(token).
EXPORT void* luma_encode4(const uint8_t* bytes,int n,const int* lengths,const int* options,
                         const uint8_t** out,int* stats,char* error,int capacity){
    try {
        auto r=std::make_unique<luma::Result>(luma::encode({bytes,size_t(n)},lengths,
              luma::Options::read(options),[](int,int){}));
        std::copy(r->stats.begin(),r->stats.end(),stats);
        for(int i=0;i<4;++i)out[i]=r->changed[i].empty()?nullptr:r->changed[i].data();
        return r.release();
    }catch(const std::exception& e){
        std::snprintf(error,capacity,"%s",e.what());
        return nullptr;
    }catch(...){
        std::snprintf(error,capacity,"编码器返回异常");
        return nullptr;
    }
}
EXPORT void luma_free(luma::Result* r){delete r;}
