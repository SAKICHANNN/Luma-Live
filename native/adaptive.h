#pragma once
#include <cmath>
#include <limits>
#include <utility>

// Quantized DCT statistics, once per image. Estimate entropy from magnitude
// categories. Measure the actual Huffman-coded file before accepting each change.
// This never changes sampling, image dimensions, markers, or the camera's lower
// bound on quantizer steps. A separate model is learned for each JPEG.

namespace luma {
namespace {
struct Frequency {
    struct Choice {int step;double err,bytes;};
    std::vector<Choice> options;
    void observe(const uint32_t* h,int initial,int limit,double weight){
        std::vector<std::pair<int,int>> nonzero;
        int count=h[0];
        for(int x=1;x<=1024;++x)if(h[x]){
            nonzero.emplace_back(x*initial,h[x]);
            count+=h[x];
        }
        if(!count||nonzero.empty()){
            options.push_back({initial,0.,0.});
            return;
        }
        double best=std::numeric_limits<double>::infinity();
        for(int step=initial;step<=limit;++step){
            uint32_t bits[12]={h[0]};
            double err=0.;
            for(auto [old,n]:nonzero){
                int level=(old+step/2)/step;
                int residual=old-step*level;
                err+=double(residual*residual)*n;
                int cats=0;
                for(int i=level;i;i>>=1)++cats;
                bits[cats]+=n;
            }
            double rate=0.;
            for(int i=0;i<12;++i)if(bits[i]){
                double p=bits[i]/double(count);
                rate+=bits[i]*(i-std::log2(p));
            }
            if(rate<best){
                best=rate;
                options.push_back({step,weight*err,rate/8.});
            }
        }
    }
};
struct AdaptiveTable {
    Frequency freq[128];
    bool ready=false,planned=false;
    int part;
    explicit AdaptiveTable(int component):part(component){}
    double anchor=0,scale=1;
    int candidate[128]{};
    std::vector<uint32_t> bins;
    void learn(jpeg_decompress_struct& d,jpeg_compress_struct& c,jvirt_barray_ptr* blocks){
        static_assert(DCTSIZE2==64);
        bins.assign(128*1025,0);
        for(int i=0;i<3;++i){
            auto& comp=d.comp_info[i];
            auto first=bins.data()+comp.quant_tbl_no*64*1025;
            for(JDIMENSION y=0;y<comp.height_in_blocks;++y){
                auto row=(*d.mem->access_virt_barray)(reinterpret_cast<j_common_ptr>(&d),blocks[i],y,1,FALSE)[0];
                for(JDIMENSION x=0;x<comp.width_in_blocks;++x){
                    auto block=row[x];
                    for(int k=0;k<64;k++)++first[k*1025+std::min(1024,std::abs(int(block[k])))];
                }
            }
        }
        for(int t=0;t<2;++t){
            auto *src=d.quant_tbl_ptrs[t];
            auto *dst=c.quant_tbl_ptrs[t];
            if(!src || !dst) continue;
            for(int k=0;k<64;k++){
                const int pos=t*64+k;
                int f=k/8+k%8;
                // Low frequencies and DC need protection even if fine detail
                // has more nonzero values. These weights are fixed across photos.
                double weight=t?(part?.30:.52):1.;
                double low=std::max(0.,(7.-f)/7.);
                double priority=k==0?12.:1.+low*low*7.8;
                int high=dst->quantval[k],old=src->quantval[k];
                freq[pos].observe(&bins[pos*1025],old,high,weight*priority);
            }
        }
        std::vector<uint32_t>().swap(bins);
        ready=true;
    }
    double choose(double price){
        double cost=0;
        for(int pos=0;pos<128;++pos){
            double best=std::numeric_limits<double>::infinity(),priceBytes=0.;
            for(auto& item:freq[pos].options){
                double loss=item.err+price*item.bytes;
                if(loss<best){
                    best=loss;
                    candidate[pos]=item.step;
                    priceBytes=item.bytes;
                }
            }
            cost+=priceBytes;
        }
        return cost;
    }
    void plan(int budget){
        double lo=0.,hi=1.e8;
        for(int j=0;j<42;j++){
            double p=(lo+hi)/2;
            if(choose(p)*scale>budget)lo=p;
            else hi=p;
        }
        anchor=choose(hi);
        planned=true;
    }
    // Only compare retries within one source, component and quality floor.
    // Equal cost alone is insufficient; require all 128 steps to match.
    bool repeated(int budget){
        if(!ready)return false;
        int previous[128];
        std::copy(candidate,candidate+128,previous);
        double last=anchor;
        plan(budget);
        return anchor==last && std::equal(candidate,candidate+128,previous);
    }
    void apply(jpeg_decompress_struct& d,jpeg_compress_struct& c,jvirt_barray_ptr* blocks, int budget){
        if(!ready)learn(d,c,blocks);
        if(!planned)plan(budget);
        planned=false;
        for(int t=0;t<2;t++)if(d.quant_tbl_ptrs[t] && c.quant_tbl_ptrs[t])
            for(int k=0;k<64;k++){
                int n=candidate[t*64+k];
                check(n>=d.quant_tbl_ptrs[t]->quantval[k] && n<=c.quant_tbl_ptrs[t]->quantval[k],
                      "自适应量化表超出范围");
                c.quant_tbl_ptrs[t]->quantval[k]=n;
            }
    }
};
}
}
