#pragma once
#include <algorithm>
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <functional>
#include <stdexcept>
#include <vector>

namespace luma {
using Bytes = std::vector<uint8_t>;
struct View {
    const uint8_t *p;
    size_t n;
    const uint8_t *at(size_t i, size_t length=1) const {
        if(i>n || length>n-i) throw std::invalid_argument("文件结构越界，已停止");
        return p+i;
    }
    View slice(size_t i, size_t length) const { return {at(i,length),length}; }
    uint16_t u16(size_t i) const { auto a=at(i,2); return (a[0]<<8)|a[1]; }
    uint32_t u32(size_t i) const { return (uint32_t(u16(i))<<16)|u16(i+2); }
    bool tag(size_t pos,const char *s) const { return !memcmp(at(pos,4),s,4); }
};
inline View view(const Bytes& b) {return {b.data(),b.size()};}
inline void check(bool ok,const char* reason){ if(!ok) throw std::runtime_error(reason); }
using Progress = std::function<void(int,int)>;  // component and percentage, may throw to cancel
struct Options {
    // adaptive bit 0 selects JPEG tables, bit 1 requests HDR-aware reduction.
    // Bit 2 optionally refines editable JPEGs after actual movie sizes are known.
    int target, mode, locked, photoQ, gainQ, videoQ, motion, hdr, main, speed, threads, adaptive, edge;
    enum Mode { Balanced, Ceiling, Quality };
    bool keep(int component) const {return locked & (1<<component);}
    static Options read(const int*);
    static constexpr int count=13;
};
struct Result {
    std::array<Bytes,4> changed;  // empty = retain original component, including metadata
    std::array<int,10> stats{};   // base & gain Q, frames x2, passes x2, payload x4
};
struct Image { Bytes data; int quality=0; };
Image fitJpeg(View src, int goal, int floor, bool exact, const Progress& progress, int component);
// Signed JPEG quality diagnostics: zero = unchanged, positive = standard
// table, negative = adaptive table bounded by its absolute quality floor.
void refineJpeg(View original, Bytes& current, int& quality, int floor,
                int component, const Progress& progress);
// Apply the same baseline tables, then optionally spend the remaining pair budget.
// 'reference' is the original JPEG or its one Q100 resize; never an exported copy.
void polishJpegs(const std::array<View,4>& reference,std::array<Bytes,2>& scaled,
                 const int* lengths,const Options& options,int budget,Result& result,
                 const Progress& progress);
std::array<Bytes,2> resizePair(View base,View gain,int edge,const Progress& progress,bool fitHighlights);
struct Movie { Bytes data; int frames=0, passes=0; };
Movie fitMovie(View src,int goal,const Options& opt,const Progress& progress,int component);
#if defined(__ANDROID__)
using PreviewFrame=std::function<void(const int32_t*,int,int,int,int,int)>;
void preview(View source,bool primary,const PreviewFrame& put);
#endif
Result encode(View source,const int* lengths,const Options& opt,const Progress& progress);
}
