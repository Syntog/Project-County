using System;

namespace ProjectCounty.Foundation;

// The Unity Windows player evaluated float expressions in wider registers.
// Keep its single-precision coefficients and storage boundaries, but accumulate
// each expression in double. A one-point change can replace a candidate and
// shift every subsequent town name and starter road ID in a generated world.
// This applies only to the atlas, before the game evaluates individual lots.
internal static class SettlementScoring
{
    static int Score(double value)=>Math.Clamp((int)(100d*(float)value+.5),0,100);

    static double Ease(double g)
    {
        if(g<=3)return 1;
        if(g<=6)return 1-(g-3)*.03f;
        if(g<=10)return .91f-(g-6)*.04f;
        if(g<=15)return .75f-(g-10)*.045f;
        if(g<=25)return .525f-(g-15)*.03f;
        if(g<40)return .225f-(g-25)*.015f;
        return 0;
    }

    internal static (int Agriculture,int Settlement,int Housing,int Commerce,int Industry,int Transportation)
        Scores(float grade,int fertility,double fresh,double drainage,bool harbor,double room,SiteAccess access)
    {
        double slope=(float)Ease(grade),field=fertility*.01f;
        double foundation=(float)(slope*(.25f+.75f*drainage));
        double port=harbor?1:0;
        double road=access.Road,freight=access.Freight,customers=access.Customers,traffic=access.Traffic,
            center=access.Center,jobs=access.Jobs,materials=access.Materials;
        return (
            Score((.55f*field+.16f*fresh+.17f*room+.12f*drainage)*(.26f+.74f*slope)),
            Score((.26f*fresh+.19f*field+.25f*road+.23f*room+.07f*port)*(.32f+.68f*room)*foundation),
            Score((.24f+.16f*drainage+.26f*road+.34f*jobs)*foundation),
            Score((.36f*customers+.28f*traffic+.22f*center+.14f*road)*foundation),
            Score((.19f+.33f*freight+.16f*fresh+.22f*materials+.1f*port)*foundation),
            Score(slope*(.44f+.21f*drainage+.20f*room+.15f*road))
        );
    }
}
