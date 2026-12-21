using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Display-only coverage at a survey vertex. Reconstruct from the existing
    // grade and occupied footprints, so an undo or reload needs no paint data.
    public readonly struct GroundWork
    {
        readonly TerrainMap map;

        public GroundWork(TerrainMap map,int step)
        {
            this.map=step<=4?map:null;
        }

        // Supply the physical height, before rendering a stitched or morphed edge.
        // X = disturbed soil, Y = unpaved verge, Z = protected building pad.
        public Vector3 Sample(int sx,int sz,float height)
        {
            if(map==null)return default;
            var p=new MapPoint(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing);
            bool nearRoad=map.Roads.Verge(p,out float gravel);
            float earth=0;
            if(nearRoad||map.EditCount>0)
            {
                float change=Math.Abs(height-map.UneditedSample(sx,sz));
                earth=Mathf.SmoothStep(0,1,(change-.035f)/.95f);
            }
            bool pad=map.Towns.OnBuildingPad(p)||map.Farms.OnFarmPad(p);
            return new Vector3(earth,gravel,pad?1:0);
        }
    }

    public sealed partial class RoadNetwork
    {
        // The road mesh owns the crisp edge. Only feather gravel outside
        // that edge, using the same span buckets and width as road grading.
        internal bool Verge(MapPoint p,out float gravel)
        {
            gravel=0;
            if(buckets.Count==0||!buckets.TryGetValue(Key(Bucket(p.X),Bucket(p.Z)),out var spans))return false;
            Path handled=null;
            foreach(var span in spans)
            {
                var path=span.Path;
                if(path==handled)continue;
                var profile=path.Profile;
                if(profile.Sidewalk>0){handled=path;continue;}
                // One straight street may have dozens of grade stations
                // in this bucket. Project onto its full axis just once.
                bool line=!path.Road.curved&&!path.Structured;
                if(line)handled=path;
                float fade=profile.Ditches?11:8;
                float reach=profile.HalfWidth+fade;
                ref readonly var a=ref path.Stations[line?0:span.Index];
                ref readonly var b=ref path.Stations[line?path.Stations.Length-1:span.Index+1];
                if(p.X<Math.Min(a.Point.X,b.Point.X)-reach||p.X>Math.Max(a.Point.X,b.Point.X)+reach||
                    p.Z<Math.Min(a.Point.Z,b.Point.Z)-reach||p.Z>Math.Max(a.Point.Z,b.Point.Z)+reach)continue;
                double dx=b.Point.X-a.Point.X,dz=b.Point.Z-a.Point.Z;
                double x=p.X-a.Point.X,z=p.Z-a.Point.Z;
                float t=(float)Math.Clamp((x*dx+z*dz)/Math.Max(.00001,dx*dx+dz*dz),0,1);
                x-=t*dx;z-=t*dz;
                double d=x*x+z*z;
                if(d>=reach*reach)continue;
                if(path.Structured)
                {
                    // Clamping to a station must not extend an approach across
                    // the ground beneath a bridge or above a tunnel.
                    if(OffGround(span,t))continue;
                    var s=t<.5f?a:b;
                    double along=(p.X-s.Point.X)*s.Direction.x+(p.Z-s.Point.Z)*s.Direction.y;
                    if(path.OnSpan(s.Distance+(float)along))continue;
                }
                float edge=(float)Math.Sqrt(d)-profile.HalfWidth;
                gravel=Math.Max(gravel,Mathf.SmoothStep(1,0,edge/fade));
                if(gravel==1)break;
            }
            return true;
        }
    }

    public sealed partial class TownSimulation
    {
        internal bool OnBuildingPad(MapPoint p)
        {
            if(parcelIndex.Count==0)return false;
            long key=ClaimKey((int)(p.X/ClaimBucket),(int)(p.Z/ClaimBucket));
            if(!parcelIndex.TryGetValue(key,out var claims))return false;
            foreach(var claim in claims)
            {
                if(!claim.Bounds.Contains(p))continue;
                if(claim.Rural==null)
                {
                    if(OnPad(claim.Home))return true;
                }
                else foreach(var home in claim.Rural.homes)
                    if(OnPad(home))return true;
            }
            return false;

            // A rural holding may contain multiple houses and a large forest.
            // Reserve just the oriented footprint plus the foundation margin.
            bool OnPad(TownHome home)
            {
                double x=p.X-home.x,z=p.Z-home.z;
                float angle=home.heading*Mathf.Deg2Rad,s=Mathf.Sin(angle),c=Mathf.Cos(angle);
                return Math.Abs(x*c-z*s)<=(home.parcel?.buildingWidth??8)*.5+3&&
                    Math.Abs(x*s+z*c)<=(home.parcel?.buildingDepth??8)*.5+3;
            }
        }
    }

    public sealed partial class FarmSimulation
    {
        // Check adjacent buckets only when the yard can cross their edge.
        // Avoid an iterator allocation per vertex or visiting every field.
        internal bool OnFarmPad(MapPoint p)
        {
            if(yards.Count==0)return false;
            int right=Bucket(p.X+YardHalf),top=Bucket(p.Z+YardHalf);
            for(int z=Bucket(p.Z-YardHalf);z<=top;z++)
            for(int x=Bucket(p.X-YardHalf);x<=right;x++)
                if(yards.TryGetValue(Key(x,z),out var nearby))
                    foreach(var farm in nearby)
                        if(Math.Abs(p.X-farm.Home.X)<=YardHalf&&Math.Abs(p.Z-farm.Home.Z)<=YardHalf)return true;
            return false;
        }
    }
}
