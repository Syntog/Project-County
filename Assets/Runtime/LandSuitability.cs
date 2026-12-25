using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public enum LandUse { Agriculture, Housing, Commerce, Industry, Settlement, Transportation }

    public readonly struct SiteSurvey
    {
        public readonly int Agriculture,Housing,Commerce,Industry,Settlement,Transportation,Fertility;
        public readonly bool Wet;
        public readonly float Grade,ConnectedAcres,Drainage,FreshWater;
        public readonly SiteAccess Access;
        public int Score(LandUse use)=>use switch
        {
            LandUse.Agriculture=>Agriculture,LandUse.Housing=>Housing,LandUse.Commerce=>Commerce,
            LandUse.Industry=>Industry,LandUse.Settlement=>Settlement,LandUse.Transportation=>Transportation,
            _=>throw new ArgumentOutOfRangeException(nameof(use))
        };
        // Ordinary building eligibility is only a terrain screen. Legal access,
        // parcel boundaries and the final footprint are checked separately.
        public bool Buildable=>!Wet&&Grade<25&&Drainage>=.2f;

        internal SiteSurvey(bool wet,float grade,int soil,float fresh,float drainage,bool harbor,
#if COUNTY_UNREAL
            float acres,float room,SiteAccess access,bool unitySurvey=false)
#else
            float acres,float room,SiteAccess access)
#endif
        {
            Wet=wet;Grade=grade;Access=access;
            Fertility=wet?0:Math.Clamp(soil,0,100);
            FreshWater=wet?0:Math.Clamp(fresh,0,1);
            Drainage=wet?0:Math.Clamp(drainage,0,1);
            ConnectedAcres=wet?0:acres;
            if(wet)
            {
                Agriculture=Housing=Commerce=Industry=Settlement=Transportation=0;
                return;
            }
#if COUNTY_UNREAL
            if(unitySurvey)
            {
                (Agriculture,Settlement,Housing,Commerce,Industry,Transportation)=
                    SettlementScoring.Scores(grade,Fertility,FreshWater,Drainage,harbor,room,access);
                return;
            }
#endif
            float slope=EaseOfUse(grade),field=Fertility*.01f;
            float foundation=slope*(.25f+.75f*Drainage);
            float port=harbor?1:0;
            Agriculture=Score((.55f*field+.16f*FreshWater+.17f*room+.12f*Drainage)*(.26f+.74f*slope));
            Settlement=Score((.26f*FreshWater+.19f*field+.25f*access.Road+.23f*room+.07f*port)*
                (.32f+.68f*room)*foundation);
            Housing=Score((.24f+.16f*Drainage+.26f*access.Road+.34f*access.Jobs)*foundation);
            Commerce=Score((.36f*access.Customers+.28f*access.Traffic+.22f*access.Center+.14f*access.Road)*foundation);
            Industry=Score((.19f+.33f*access.Freight+.16f*FreshWater+.22f*access.Materials+.1f*port)*foundation);
            Transportation=Score(slope*(.44f+.21f*Drainage+.20f*room+.15f*access.Road));
        }

        static int Score(float value)=>Math.Clamp((int)(100*value+.5f),0,100);

        // Piecewise linear weights keep changes continuous at the grade bands.
        static float EaseOfUse(float g)
        {
            if(g<=3)return 1;
            if(g<=6)return 1-(g-3)*.03f;
            if(g<=10)return .91f-(g-6)*.04f;
            if(g<=15)return .75f-(g-10)*.045f;
            if(g<=25)return .525f-(g-15)*.03f;
            if(g<40)return .225f-(g-25)*.015f;
            return 0;
        }

        // Keep a site's physical housing score independent of the owner's
        // choice. Only rank vacant, otherwise legal lots by conversion cost.
        public float HousingPriority(LandConversion policy,float demand)
        {
            if(!Buildable)return 0;
            float protection=policy==LandConversion.Unrestricted?.02f:.34f-.27f*Math.Clamp(demand,0,1);
            return Math.Max(0,Housing-Fertility*protection);
        }
    }

    public sealed class LandSuitability
    {
        readonly TerrainMap map;
        readonly LandAccess routes;
        internal Func<MapPoint,bool> SurfaceWater;
        const int Side=7,Center=Side*Side/2;
        const double Step=2*TerrainMap.Spacing;
        const float Acres=(float)(Step*Step/4046.8564224);
        const float MaxRise=(float)(.15*Step);

        internal LandSuitability(TerrainMap map)
        {
            this.map=map;
            routes=new LandAccess(map);
        }

        bool InBounds(MapPoint p)=>p.X>=0&&p.Z>=0&&p.X<=map.ExtentMetres&&p.Z<=map.ExtentMetres;

        bool Flooded(MapPoint p)=>SurfaceWater!=null&&SurfaceWater(p);

        internal SiteAccess AccessAt(MapPoint p)=>routes.At(p.X,p.Z);

        // Close-up heatmap samples share most of their 7 x 7 neighborhood.
        // Cache exact coordinates for one pass only. Placement, pinning and
        // simulation queries always read live terrain and water.
        internal sealed class SurveyBatch
        {
            internal readonly Dictionary<(double,double),(float height,byte water,float level)> points=new();
            internal readonly Dictionary<(double,double),bool> crossings=new();
            internal void Clear(){points.Clear();crossings.Clear();}
        }

        public SiteSurvey At(double x,double z)=>At(x,z,null);
        internal SiteSurvey At(double x,double z,SurveyBatch batch)=>Survey(x,z,batch,true);

        // Farm reviews use exactly the same soil, drainage and terrain score.
        // No part of Agriculture depends on the jobs and freight route survey.
        internal int AgricultureAt(double x,double z)=>Survey(x,z,null,false).Agriculture;

        // Previews require the physical housing thresholds only. Sale ranking
        // also needs road and job access, but only for a usable foundation.
        // Neither housing decision uses the connected agricultural acreage.
        internal SiteSurvey HousingAt(double x,double z,bool rank=false)=>Survey(x,z,null,rank,true);

        SiteSurvey Survey(double x,double z,SurveyBatch batch,bool includeAccess,bool housing=false)
        {
            var p=new MapPoint(x,z);
            if(!InBounds(p))throw new ArgumentOutOfRangeException(nameof(x),"Site is outside the region.");
            var access=includeAccess&&!housing?routes.At(x,z):default;
            var region=map.World?.Survey;
            int cell=region?.Index(x,z)??0;
            float soil=housing?0:map.Fertility(p);
            if(map.WaterKind(x,z)!=0||Flooded(p))
                return new SiteSurvey(true,0,0,0,0,false,0,0,access);

            float h=map.GroundHeight(p),drainage=region?.Drainage(cell)??1;
            // Every following bank and water test can only lower drainage.
            // The regional ceiling therefore rules some sites out immediately.
            if(housing&&drainage<.2f)
                return new SiteSurvey(false,0,0,0,drainage,false,0,0,default);
            float fresh=region?.Fresh(cell)??0;
            // Resolve a low bank and a high terrace even inside one atlas cell.
            // No interpolation across water, steep drops or the map rim.
            Span<float> heights=stackalloc float[Side*Side];
            for(int j=0,k=0;j<Side;j++)
            for(int i=0;i<Side;i++,k++)
            {
                if(k==Center){heights[k]=h;continue;}
                var q=new MapPoint(x+(i-Side/2)*Step,z+(j-Side/2)*Step);
                heights[k]=float.NaN;
                if(!InBounds(q))continue;
                if(batch==null||!batch.points.TryGetValue((q.X,q.Z),out var point))
                {
                    byte water=map.WaterAt(q.X,q.Z,out float level);
                    point=(water!=0||Flooded(q)?float.NaN:map.GroundHeight(q),water,level);
                    if(batch!=null)batch.points[(q.X,q.Z)]=point;
                }
                if(float.IsNaN(point.height))
                {
                    if(point.water>=2)fresh=Math.Max(fresh,Math.Clamp(1-Math.Abs(h-point.level)*.0125f,0,1));
                    if(point.water!=0)drainage=Math.Min(drainage,Math.Clamp(.16f+.21f*(h-point.level),.1f,1));
                    else drainage=Math.Min(drainage,.5f);
                    continue;
                }
                heights[k]=point.height;
            }
            float grade=GradeAt(p,h);
            if(housing)
            {
                if(includeAccess&&grade<25&&drainage>=.2f){access=routes.At(x,z);soil=map.Fertility(p);}
                return new SiteSurvey(false,grade,Mathf.RoundToInt(soil),fresh,drainage,false,0,0,access);
            }
            int count=Connected(p,heights,batch);
            float coverage=count/(float)(Side*Side);
            float room=coverage*(.5f+.5f*(region?.Room(cell)??1));
            return new SiteSurvey(false,grade,Mathf.RoundToInt(soil),fresh,drainage,
                region?.Harbor(cell)??false,count*Acres,room,access);
        }

        // A centred difference would cancel the two sides of a narrow crest.
        float GradeAt(MapPoint p,float h)
        {
            const double r=TerrainMap.Spacing;
            float east=Math.Max(Math.Abs(map.GroundHeight(new MapPoint(p.X+r,p.Z))-h),
                Math.Abs(map.GroundHeight(new MapPoint(p.X-r,p.Z))-h));
            float north=Math.Max(Math.Abs(map.GroundHeight(new MapPoint(p.X,p.Z+r))-h),
                Math.Abs(map.GroundHeight(new MapPoint(p.X,p.Z-r))-h));
            return MathF.Sqrt(east*east+north*north)*(float)(100/r);
        }

        // A four-neighbour walk measures reachable ground, not a count of
        // disconnected level pixels. Reject links over the grade limit and
        // check the midpoint for channels narrower than the survey lattice.
        int Connected(MapPoint center,Span<float> heights,SurveyBatch batch)
        {
            Span<int> queue=stackalloc int[Side*Side];
            int tail=1;
            queue[0]=Center;
            ulong visited=1UL<<Center;
            for(int n=0;n<tail;n++)
            {
                int a=queue[n];
                for(int d=0;d<4;d++)
                {
                    if(d==0&&a%Side==0||d==1&&a%Side==Side-1)continue;
                    int b=a+(d==0?-1:d==1?1:d==2?-Side:Side);
                    if((uint)b>=Side*Side||(visited&(1UL<<b))!=0)continue;
                    if(float.IsNaN(heights[b])||Math.Abs(heights[a]-heights[b])>MaxRise)continue;
                    double x=center.X+(a%Side+b%Side-Side+1)*Step*.5;
                    double z=center.Z+(a/Side+b/Side-Side+1)*Step*.5;
                    if(batch==null||!batch.crossings.TryGetValue((x,z),out bool wet))
                    {
                        var shores=map.World?.Shores;
                        wet=(shores!=null?shores.Signed(x,z)>=0:map.WaterKind(x,z)!=0)||Flooded(new MapPoint(x,z));
                        if(batch!=null)batch.crossings[(x,z)]=wet;
                    }
                    if(wet)continue;
                    visited|=1UL<<b;
                    queue[tail++]=b;
                }
            }
            return tail;
        }

        // A dry centre alone is insufficient. Test a rotated grid over the
        // whole foundation, including all edges, against the real stream banks,
        // temporary flooding and the edited height field.
        public bool CanBuild(MapPoint center,Vector2 axis,float width,float depth,Func<MapPoint,bool> wet)
        {
            if(!InBounds(center)||!float.IsFinite(width)||!float.IsFinite(depth)||width<=0||depth<=0||
                width>map.ExtentMetres||depth>map.ExtentMetres||!(axis.sqrMagnitude>0))return false;
            axis.Normalize();
            if(!(axis.sqrMagnitude>=.99f)||GradeAt(center,map.GroundHeight(center))>=25)return false;
            int nx=2*(int)Math.Ceiling(width/8),nz=2*(int)Math.Ceiling(depth/8);
            float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
            for(int i=0;i<=nx;i++)
            for(int j=0;j<=nz;j++)
            {
                double u=(i/(double)nx-.5)*width,v=(j/(double)nz-.5)*depth;
                var q=new MapPoint(center.X+axis.x*u-axis.y*v,center.Z+axis.y*u+axis.x*v);
                if(!InBounds(q)||(wet??SurfaceWater)?.Invoke(q)==true)return false;
                var bank=map.World?.Shores;
                if(bank!=null?bank.Signed(q.X,q.Z)*bank.CellSize>=-3:map.WaterKind(q.X,q.Z)!=0)return false;
                float h=map.GroundHeight(q);
                lo=Math.Min(lo,h);hi=Math.Max(hi,h);
            }
            return hi-lo<.25f*Math.Max(width,depth);
        }
    }
}
