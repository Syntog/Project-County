#pragma once

// The simulation host runs without a UWorld or engine DLLs. This private
// adapter supplies the value/container operations used by the TL8 kernel.
#include <algorithm>
#include <array>
#include <atomic>
#include <cfloat>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <exception>
#include <memory>
#include <mutex>
#include <numbers>
#include <stdexcept>
#include <thread>
#include <utility>
#include <vector>
#include "CountyNoiseTables.inl"

using int32 = std::int32_t;
using uint32 = std::uint32_t;
using uint8 = std::uint8_t;
using TCHAR = char;
constexpr int INDEX_NONE = -1;
constexpr float UE_PI = std::numbers::pi_v<float>;
constexpr float UE_TWO_PI = UE_PI*2.f;
#define UE_ARRAY_COUNT(a) (sizeof(a)/sizeof((a)[0]))
#define TEXT(s) s
#define check(expr) do { if(!(expr))throw std::logic_error(#expr); } while(false)
enum class ESPMode { ThreadSafe };
enum class EAllowShrinking { No };
enum class EParallelForFlags { None,ForceSingleThread };
template<typename T,ESPMode> using TSharedPtr=std::shared_ptr<T>;
template<typename T,ESPMode> auto MakeShared(){return std::make_shared<T>();}
template<typename T> auto&& MoveTemp(T& x){return std::move(x);}
template<typename T> void Swap(T& a,T& b){std::swap(a,b);}
template<typename T,int N> using TStaticArray=std::array<T,N>;
template<int> struct TInlineAllocator {};
using FCriticalSection=std::mutex;
struct FScopeLock : std::lock_guard<std::mutex>
{
    explicit FScopeLock(std::mutex* lock):std::lock_guard<std::mutex>(*lock){}
};
namespace FMemory {inline void Memcpy(void* a,const void* b,size_t n){std::memcpy(a,b,n);}}
namespace Algo {template<class A> void Reverse(A& a){std::reverse(a.begin(),a.end());}}

template<typename T,class Alloc=void> class TArray:public std::vector<T>
{
public:
    int32 Num()const{return static_cast<int32>(this->size());}
    bool IsEmpty()const{return this->empty();}
    bool IsValidIndex(int i)const{return i>=0&&i<Num();}
    void Init(const T& value,int n){this->assign(n,value);}
    void Reset(int reserve=0){this->clear();this->reserve(reserve);}
    void Empty(){std::vector<T>().swap(*this);}
    void Reserve(int n){this->reserve(n);}
    void SetNum(int n){this->resize(n);}
    void SetNumUninitialized(int n){SetNum(n);}
    void SetNumZeroed(int n){this->assign(n,T{});}
    T* GetData(){return this->data();}
    const T* GetData()const{return this->data();}
    T& Last(){return this->back();}
    const T& Last()const{return this->back();}
    int Add(T value){this->push_back(std::move(value));return Num()-1;}
    template<class F> void RemoveAll(F keepOut){this->erase(std::remove_if(this->begin(),this->end(),keepOut),this->end());}
    template<class F> void Sort(F less){std::sort(this->begin(),this->end(),less);}
    template<class F> void HeapPush(T value,F less)
    {
        Add(std::move(value));
        std::push_heap(this->begin(),this->end(),[&](const T& a,const T& b){return less(b,a);});
    }
    template<class F> void HeapPop(T& value,F less,EAllowShrinking)
    {
        std::pop_heap(this->begin(),this->end(),[&](const T& a,const T& b){return less(b,a);});
        value=std::move(this->back());
        this->pop_back();
    }
};

struct FVector2D
{
    double X=0.,Y=0.;
    static const FVector2D ZeroVector;
    constexpr FVector2D()=default;
    constexpr FVector2D(double x,double y):X(x),Y(y){}
    FVector2D operator-()const{return {-X,-Y};}
    FVector2D operator+(FVector2D b)const{return {X+b.X,Y+b.Y};}
    FVector2D operator-(FVector2D b)const{return {X-b.X,Y-b.Y};}
    FVector2D operator*(double b)const{return {X*b,Y*b};}
    FVector2D operator/(double b)const{return {X/b,Y/b};}
    friend FVector2D operator*(double a,FVector2D b){return b*a;}
    FVector2D& operator+=(FVector2D b){X+=b.X;Y+=b.Y;return *this;}
    FVector2D& operator-=(FVector2D b){X-=b.X;Y-=b.Y;return *this;}
    FVector2D& operator*=(double k){X*=k;Y*=k;return *this;}
    double GetAbsMax()const{return std::max(std::abs(X),std::abs(Y));}
    double GetMax()const{return std::max(X,Y);}
    double GetMin()const{return std::min(X,Y);}
    double SizeSquared()const{return X*X+Y*Y;}
    double Size()const{return std::sqrt(SizeSquared());}
    FVector2D GetSafeNormal(double tolerance=1.e-8)const{return SizeSquared()>tolerance?*this*(1./Size()):ZeroVector;}
    bool IsNearlyZero()const{return GetAbsMax()<=1.e-4;}
    bool IsZero()const{return X==0.&&Y==0.;}
    static double DotProduct(FVector2D a,FVector2D b){return a.X*b.X+a.Y*b.Y;}
    static double Distance(FVector2D a,FVector2D b){return (a-b).Size();}
};
inline const FVector2D FVector2D::ZeroVector{};
struct FVector2f {float X=0,Y=0;};
struct FVector3f
{
    float X=0,Y=0,Z=0;
    static const FVector3f ZeroVector;
    FVector3f operator+(FVector3f b)const{return {X+b.X,Y+b.Y,Z+b.Z};}
    FVector3f operator-(FVector3f b)const{return {X-b.X,Y-b.Y,Z-b.Z};}
    FVector3f operator*(float k)const{return {X*k,Y*k,Z*k};}
};
inline const FVector3f FVector3f::ZeroVector{};
struct FVector4f
{
    float X=0,Y=0,Z=0,W=0;
    FVector4f operator+(FVector4f b)const{return {X+b.X,Y+b.Y,Z+b.Z,W+b.W};}
    FVector4f operator-(FVector4f b)const{return {X-b.X,Y-b.Y,Z-b.Z,W-b.W};}
    FVector4f operator*(float k)const{return {X*k,Y*k,Z*k,W*k};}
};

namespace FMath
{
    inline auto Abs(auto x){return std::abs(x);}
    inline auto Square(auto x){return x*x;}
    inline auto Sign(auto x){return (x>0)-(x<0);}
    inline auto Sqrt(auto x){return std::sqrt(x);}
    inline auto Sin(auto x){return std::sin(x);}
    inline auto Cos(auto x){return std::cos(x);}
    inline auto Log2(auto x){return std::log2(x);}
    inline auto Atan2(auto a,auto b){return std::atan2(a,b);}
    inline auto Pow(auto a,auto b){return std::pow(a,b);}
    inline bool IsFinite(double x){return std::isfinite(x);}
    inline double FloorToDouble(double x){return std::floor(x);}
    inline int FloorToInt32(double x){return int(std::floor(x));}
    inline int RoundToInt(double x){return FloorToInt32(x+.5);}
    inline int CeilToInt(double x){return int(std::ceil(x));}
    inline auto Min(auto a,auto b){return a<b?a:b;}
    inline auto Max(auto a,auto b){return a>b?a:b;}
    inline auto Min3(auto a,auto b,auto c){return Min(Min(a,b),c);}
    inline auto Max3(auto a,auto b,auto c){return Max(Max(a,b),c);}
    inline auto Clamp(auto x,auto low,auto high){return Min(Max(x,low),high);}
    inline auto Lerp(auto a,auto b,auto t){return a+(b-a)*t;}
    inline auto SmoothStep(auto low,auto high,auto x)
    {
        auto t=Clamp((x-low)/(high-low),0,1);
        return t*t*(3-2*t);
    }
    inline double CubicInterp(double a,double da,double b,double db,double t)
    {
        const double q=t*t,c=q*t;
        return a*(2*c-3*q+1)+da*(c-2*q+t)+db*(c-q)+b*(3*q-2*c);
    }

    // TL8 rainfall uses the engine's single-precision 2D gradient basis.
    inline float PerlinNoise2D(FVector2D p)
    {
        const float x=float(p.X),y=float(p.Y);
        const int i=FloorToInt32(x),j=FloorToInt32(y);
        const float u=x-i,v=y-j;
        auto curve=[](float a){return a*a*a*(a*(a*6.f-15.f)+10.f);};
        auto corner=[&](int dx,int dy)
        {
            const int d=LabPermutation[(LabPermutation[(i+dx)&255]+j+dy)&255]&7;
            const float a=(d==2||d==6)?0.f:(d>=3&&d<=5)?dx-u:u-dx;
            return a+((d&3)==0?0.f:d<4?v-dy:dy-v);
        };
        return Lerp(Lerp(corner(0,0),corner(1,0),curve(u)),
                    Lerp(corner(0,1),corner(1,1),curve(u)),curve(v));
    }
}

struct FRandomStream
{
    uint32 State;
    explicit FRandomStream(int32 seed):State(uint32(seed)){}
    float FRand(){State=State*196314165u+907633515u;return float(State>>9)/8388608.f;}
    double FRandRange(double a,double b){return a+(b-a)*FRand();}
    int RandRange(int a,int b){return a+int(FRand()*(b-a+1));}
};

// Keep native work bounded when a preview and a live simulation coexist.
template<class F> void ParallelFor(int rows,F body,EParallelForFlags flags=EParallelForFlags::None)
{
    const unsigned limit=std::clamp(std::thread::hardware_concurrency(),1u,16u);
    if(rows<32||flags==EParallelForFlags::ForceSingleThread||limit==1)
    {
        for(int i=0;i<rows;++i)body(i);
        return;
    }
    std::atomic<int> next{0};
    std::exception_ptr failure;
    std::mutex guard;
    auto run=[&]()
    {
        try
        {
            for(int i;(i=next.fetch_add(1))<rows;)body(i);
        }
        catch(...)
        {
            next.store(rows);
            std::lock_guard lock(guard);
            if(!failure)failure=std::current_exception();
        }
    };
    std::vector<std::jthread> threads;
    for(unsigned i=1;i<limit;++i)threads.emplace_back(run);
    run();
    threads.clear(); // Join all workers before returning a failed survey.
    if(failure)std::rethrow_exception(failure);
}
