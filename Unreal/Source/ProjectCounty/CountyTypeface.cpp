#include "CountyGame.h"
#include "Engine/Engine.h"
#include "Engine/Texture2D.h"
#if PLATFORM_WINDOWS
#include "Windows/WindowsHWrapper.h"
#endif

namespace
{
    constexpr int Side=16;
    constexpr TCHAR Symbols[]=TEXT("\u203a\u2022\u2192\u2013\u2014\u2026\u2019\u2212\u25b2\u25bc");
    int Letter(TCHAR Ch)
    {
        if(Ch>=32 && Ch<256)return int(Ch);
        if(Ch<32)return ' ';
        for(int I=0;Symbols[I];++I)if(Symbols[I]==Ch)return I;
        return '?';
    }
}

// Use the player's installed typeface, as the original Windows workshop does.
// Only the glyph masks and advances for sizes actually drawn live in memory.
int32 ACountyHUD::PrepareLetters(float Size,bool Bold)
{
    const int Height=FMath::Clamp(FMath::RoundToInt(Size*Unit),10,30);
    const int Key=Bold?-Height:Height;
    if(LetterWidths.Contains(Key))return Key;
    auto& Metrics=LetterWidths.Add(Key);
#if PLATFORM_WINDOWS
    const int Cell=Height+10,Width=Cell*Side;
    BITMAPINFO Info{};
    Info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
    Info.bmiHeader.biWidth=Width;
    Info.bmiHeader.biHeight=-Width;
    Info.bmiHeader.biPlanes=1;
    Info.bmiHeader.biBitCount=32;
    Info.bmiHeader.biCompression=BI_RGB;
    HDC DC=CreateCompatibleDC(nullptr);
    if(!DC)return Key;
    void* Pixels=nullptr;
    HBITMAP Sheet=CreateDIBSection(DC,&Info,DIB_RGB_COLORS,&Pixels,nullptr,0);
    HFONT Face=CreateFontW(-Height,0,0,0,Bold?FW_BOLD:FW_NORMAL,0,0,0,DEFAULT_CHARSET,
        OUT_TT_PRECIS,CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,L"Bahnschrift");
    if(Sheet && Face && Pixels)
    {
        auto OldFont=SelectObject(DC,Face);
        auto OldImage=SelectObject(DC,Sheet);
        FMemory::Memzero(Pixels,Width*Width*4);
        SetTextColor(DC,0xFFFFFF);
        SetBkMode(DC,TRANSPARENT);
        TEXTMETRICW TM{};
        GetTextMetricsW(DC,&TM);
        Metrics.SetNumZeroed(256);
        for(int I=0;I<256;++I)
        {
            const WCHAR Character=I<32?(I<int(UE_ARRAY_COUNT(Symbols))-1?Symbols[I]:' '):WCHAR(I);
            SIZE Bounds{};
            GetTextExtentPoint32W(DC,&Character,1,&Bounds);
            Metrics[I]=Bounds.cx;
            TextOutW(DC,(I%Side)*Cell+4,(I/Side)*Cell+(Cell-TM.tmHeight)/2,&Character,1);
        }
        GdiFlush();
        TArray<FColor> Colors;
        Colors.SetNumUninitialized(Width*Width);
        for(int I=0;I<Colors.Num();++I)
            Colors[I]=FColor(255,255,255,static_cast<uint8*>(Pixels)[4*I]);
        const TConstArrayView64<uint8> Bytes(reinterpret_cast<const uint8*>(Colors.GetData()),Colors.Num()*sizeof(FColor));
        if(UTexture2D* Texture=UTexture2D::CreateTransient(Width,Width,PF_B8G8R8A8,NAME_None,Bytes))
        {
            Texture->Filter=TF_Bilinear;
            Texture->UpdateResource();
            LetterSheets.Add(Key,Texture);
        }
        SelectObject(DC,OldImage);
        SelectObject(DC,OldFont);
    }
    if(Face)DeleteObject(Face);
    if(Sheet)DeleteObject(Sheet);
    DeleteDC(DC);
#endif
    return Key;
}

float ACountyHUD::TextWidth(const FString& Text,float Size,bool Bold)
{
    const int Key=PrepareLetters(Size,Bold);
    if(LetterSheets.Contains(Key))
    {
        const auto& Widths=LetterWidths.FindChecked(Key);
        int Advance=0;
        for(auto Ch:Text)Advance+=Widths[Letter(Ch)];
        return Advance*Size/FMath::Abs(Key);
    }
    float W,H;GetTextSize(Text,W,H,GEngine->GetLargeFont());
    return Size*W/FMath::Max(H,1.f);
}

void ACountyHUD::Label(const FString& Text,float X,float Y,float Size,FLinearColor Color,float Limit,bool Bold)
{
    if(Text.IsEmpty()||Size<=0)return;
    const int Key=PrepareLetters(Size,Bold);
    const float Scale=Size*Unit/FMath::Abs(Key);
    if(const auto* Sheet=LetterSheets.Find(Key))
    {
        const auto& Widths=LetterWidths.FindChecked(Key);
        const float Cell=(FMath::Abs(Key)+10)*Scale;
        const float Top=FMath::RoundToFloat(Y*Unit-5*Scale);
        float At=X*Unit;
        const bool Shorten=Limit>0 && TextWidth(Text,Size,Bold)>Limit;
        auto Paint=[&](int I)
        {
            if(I!=' ' && I!=160)
                DrawTexture(Sheet->Get(),FMath::RoundToFloat(At-4*Scale),Top,Cell,Cell,
                    float(I%Side)/Side,float(I/Side)/Side,1.f/Side,1.f/Side,Color,BLEND_Translucent);
            At+=Widths[I]*Scale;
        };
        const int Dots=Letter(0x2026);
        for(auto Ch:Text)
        {
            const int I=Letter(Ch);
            if(Shorten && At+(Widths[I]+Widths[Dots])*Scale>(X+Limit)*Unit)
            {
                if(At+Widths[Dots]*Scale<=(X+Limit)*Unit)Paint(Dots);
                break;
            }
            Paint(I);
        }
        return;
    }
    float W,H;GetTextSize(TEXT("Ag"),W,H,GEngine->GetLargeFont());
    FString Display=Text;
    while(Limit>0 && !Display.IsEmpty() && TextWidth(Display,Size,Bold)>Limit)Display.LeftChopInline(1);
    DrawText(Display,Color,X*Unit,Y*Unit,GEngine->GetLargeFont(),Unit*Size/FMath::Max(H,1.f),false);
}
