using System;
using System.Collections.Generic;

namespace ProjectCounty.Foundation;

public sealed partial class CountyController
{
    bool IsCrossing()=>Map.GraniteNarrows;

    // Granite Narrows is a hand-shaped section of the original Cedar Coast
    // lake. The channel uses its existing water body and 56 m waterline.
    const int NarrowsX=723800,NarrowsZ=808300;

    static void NarrowsCamera(County c)
    {
        c.Focus=new MapPoint(NarrowsX,NarrowsZ);
        c.Span=650;
        c.Yaw=-62;
        c.Pitch=26;
    }

    static County GraniteNarrows()
    {
        var map=new TerrainMap(manualRoadsOnly:true){GraniteNarrows=true};
        static MapPoint At(double x,double z)=>new(NarrowsX+x,NarrowsZ+z);
        var sculpt=new List<TerrainMap.SavedSample>();
        const double step=TerrainMap.Spacing;
        for(int j=(int)((NarrowsZ-980)/step);j*step<NarrowsZ+1020;j++)
        for(int i=(int)((NarrowsX-1520)/step);i*step<NarrowsX+1520;i++)
        {
            double x=i*step-NarrowsX,z=j*step-NarrowsZ;
            double blend=NarrowsBlend(x,z);
            if(blend<=0)continue;
            double ground=map.NaturalHeight(i*step,j*step);
            double h=ground+(NarrowsHeight(x,z)-ground)*blend;
            sculpt.Add(new TerrainMap.SavedSample{x=i,z=j,height=(float)h});
        }
        // Apply the design as ordinary elevation samples before creating the
        // session, so it is editable and does not populate the player's undo stack.
        map.ApplyRemote(sculpt.ToArray());
        var c=new County(map,"Granite Narrows");
        NarrowsCamera(c);
        try
        {
            void Road(MapPoint a,MapPoint b,MapPoint? control=null,RoadStructure mode=RoadStructure.Surface,
                float lift=0,RoadType type=RoadType.RegionalHighway)
            {
                var request=RoadRequest.Between(a,b,control,type:type);
                request.structure=mode;
                request.lift=lift;
                request.surveyed=true;
                Require(c.Session.BuildRoad(request),c.Message??"Unable to build the mountain road.");
            }
            Road(At(-178,0),At(178,0),mode:RoadStructure.Bridge,lift:1.95f);
            Road(At(178,0),At(298,0));
            Road(At(298,0),At(728,0),mode:RoadStructure.Tunnel,lift:2.1f);
            Road(At(728,0),At(1060,-164),At(911,0));
            Road(At(-178,0),At(-435,-94),At(-314,0));
            Road(At(-435,-94),At(-675,-94),At(-555,-187));
            Road(At(-675,-94),At(-1050,54),At(-866,54));
            Road(At(-435,-94),At(-489,-426),At(-310,-255),type:RoadType.RuralGravel);
            return c;
        }
        catch{c.Dispose();throw;}
    }

    static double Ramp(double x)
    {
        double f=Math.Clamp(x,0,1);
        return f*f*(3-2*f);
    }

    static double NarrowsBlend(double x,double z)
    {
        double edge=Math.Abs(x)+53*Math.Sin(z/138)+24*Math.Sin(z/41);
        double shore=Math.Abs(z)+80*Math.Sin(x/221)+48*Math.Cos(x/117);
        return Ramp((1480-edge)/320)*Ramp((875-shore)/301);
    }

    static double NarrowsHeight(double x,double z)
    {
        // Wind the lake between two rock shelves. Taper the ridge along
        // the south bank, opening a clear view up the valley from the bridge.
        static double Sq(double t)=>t*t;
        double channel=41*Math.Sin(z/163)-17*Math.Sin(z/82)+.10*z;
        double bank=Math.Abs(x-channel)-.0011*z*z+5*Math.Sin(z/33);
        double ripple=3.3*Math.Sin(x/64+Math.Sin(z/57))+1.8*Math.Cos((x+z)/28)+
            1.1*Math.Cos((x-z)/19)+.7*Math.Sin(x/11+z/8);
        double shelf=82+.014*x+5*Math.Sin((x-2*z)/160)+ripple;
        // Buttresses and scored rock faces on the ridge between the portals.
        double ridge=x-511-58*Math.Sin(z/159)+8*Math.Sin(z/29);
        double spine=Ramp((207-Math.Abs(ridge))/171);
        double peak=92+24*Math.Sin((z+63)/111)+ripple*1.8;
        shelf+=spine*peak*Ramp((735-Math.Abs(z))/510);
        shelf+=115*Math.Exp(-Sq((x+509)/290)-Sq((z-436)/188));
        shelf+=58*Math.Exp(-Sq((x+846)/164)-Sq((z+357)/142));
        // Shallow opposing shelves keep the viaduct approaches below the
        // highway's recommended grade, with room above the natural waterline.
        double seat=Ramp((275-Math.Abs(x))/106)*Ramp((110-Math.Abs(z))/82);
        shelf+=(83+.003*x-shelf)*seat;
        double water=34+4*Math.Sin(z/79)+ripple;
        return water+(shelf-water)*Ramp((bank-14)/119);
    }

    static bool NarrowsGroves(MapPoint p,float height,out float density)
    {
        density=0;
        double x=p.X-NarrowsX,z=p.Z-NarrowsZ;
        if(Math.Abs(x)>1520||Math.Abs(z)>1020||NarrowsBlend(x,z)<=0)return false;
        if(height<TerrainMap.LakeHeight+1.2)return true;
        double stand=.29+.20*Math.Sin((x+z)/83)+.18*Math.Cos(x/41-z/117)+.13*Math.Cos((x+2*z)/52);
        density=(float)(Math.Clamp(stand,.025,.84)*(1-.83*Ramp((height-125)/60)));
        return true;
    }
}
