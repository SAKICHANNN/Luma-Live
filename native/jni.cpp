#include "core.h"
#include <jni.h>
#include <type_traits>

namespace {
struct Source {
    JNIEnv* env;
    jbyteArray array;
    jbyte* ptr;
    ~Source(){ if(ptr)env->ReleaseByteArrayElements(array,ptr,JNI_ABORT); }
};
}
extern "C" JNIEXPORT jobjectArray JNICALL
Java_studio_luma_live_Codec_transform(JNIEnv* e,jclass,jbyteArray input,jintArray lengths,
                                     jintArray options,jintArray stats,jobject listener){
    static_assert(std::is_same<jint,int>::value,"Expected 32 bit int");
    try {
        luma::check(input && lengths && options && stats && listener &&
                    e->GetArrayLength(lengths)==5 && e->GetArrayLength(options)==luma::Options::count &&
                    e->GetArrayLength(stats)==10,"调用参数错误");
        int sizes[5],settings[luma::Options::count];
        e->GetIntArrayRegion(lengths,0,5,sizes);
        e->GetIntArrayRegion(options,0,luma::Options::count,settings);
        auto callback=e->GetMethodID(e->GetObjectClass(listener),"progress","(II)Z");
        if(!callback || e->ExceptionCheck())return nullptr;
        luma::Result result;
        {
            Source src{e,input,e->GetByteArrayElements(input,nullptr)};
            if(!src.ptr)return nullptr;
            result=luma::encode({reinterpret_cast<uint8_t*>(src.ptr),size_t(e->GetArrayLength(input))},
                sizes,luma::Options::read(settings),[&](int i,int pct){
                    auto ok=e->CallBooleanMethod(listener,callback,i,pct);
                    luma::check(!e->ExceptionCheck() && ok,"已取消，未保存副本");
                });
        }
        auto list=e->NewObjectArray(4,e->FindClass("[B"),nullptr);
        if(!list)return nullptr;
        for(int i=0;i<4;++i){
            auto& b=result.changed[i];
            if(b.empty())continue;
            auto a=e->NewByteArray(jsize(b.size()));
            if(!a)return nullptr;
            e->SetByteArrayRegion(a,0,jsize(b.size()),reinterpret_cast<const jbyte*>(b.data()));
            e->SetObjectArrayElement(list,i,a);
            e->DeleteLocalRef(a);
            if(e->ExceptionCheck())return nullptr;
        }
        e->SetIntArrayRegion(stats,0,10,result.stats.data());
        return list;
    }catch(const std::exception& error){
        if(!e->ExceptionCheck())e->ThrowNew(e->FindClass("java/lang/IllegalArgumentException"),error.what());
    }catch(...){
        if(!e->ExceptionCheck())e->ThrowNew(e->FindClass("java/lang/IllegalArgumentException"),"本机编码器异常");
    }
    return nullptr;
}

extern "C" JNIEXPORT void JNICALL
Java_studio_luma_live_OfflinePlayer_frames(JNIEnv* e,jobject self,jbyteArray input,jint offset,jint length,jboolean primary){
    try {
        auto callback=e->GetMethodID(e->GetObjectClass(self),"addFrame","([IIIIII)Z");
        if(!callback || e->ExceptionCheck())return;
        luma::check(input && offset>=0 && length>0 && length<=80000000,"预览参数不完整");
        Source source{e,input,e->GetByteArrayElements(input,nullptr)};
        if(!source.ptr)return;
        luma::View data{reinterpret_cast<uint8_t*>(source.ptr),size_t(e->GetArrayLength(input))};
        jintArray rgb=nullptr;
        luma::preview(data.slice(offset,length),primary,[&](const int32_t* pixels,int w,int h,int angle,int ts,int total){
            if(!rgb)rgb=e->NewIntArray(w*h);
            luma::check(rgb,"预览内存不足");
            e->SetIntArrayRegion(rgb,0,w*h,pixels);
            if(e->ExceptionCheck())throw std::runtime_error("预览内存不足");
            bool ok=e->CallBooleanMethod(self,callback,rgb,w,h,angle,ts,total);
            luma::check(!e->ExceptionCheck() && ok,"已关闭预览");
        });
    }catch(const std::exception& err){
        if(!e->ExceptionCheck())e->ThrowNew(e->FindClass("java/lang/IllegalArgumentException"),err.what());
    }catch(...){
        if(!e->ExceptionCheck())e->ThrowNew(e->FindClass("java/lang/IllegalArgumentException"),"预览准备失败");
    }
}
