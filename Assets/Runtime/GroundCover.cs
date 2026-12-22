using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Presentation only. All four channels are evaluated in metres on the
    // survey grid, independently of camera range, graphics settings and tiles.
    public static class GroundCover
    {
        public static Vector4 Sample(TerrainMap map,int sx,int sz,float height,Vector3 normal)=>
            Sample(map,sx,sz,height,normal,map.Fertility(new MapPoint(sx*TerrainMap.Spacing,sz*TerrainMap.Spacing)),map.Sample);

        static float Rise(float a,float b,float x)
        {
            float t=Math.Clamp((x-a)/(b-a),0,1);
            return t*t*(3-2*t);
        }

        // X damp ground, Y sun-dried turf, Z talus, W exposed river sediment.
        internal static Vector4 Sample(TerrainMap map,int sx,int sz,float height,Vector3 normal,float fertility,
            Func<int,int,float> read)
        {
            var world=map.World;
            if(world?.Shores==null)return default;
            // A fixed 49 m reach resolves the concavity of a hollow even if
            // its two sides are on different tiles. A planar slope cancels.
            const int r=4;
            const float span=(float)(r*TerrainMap.Spacing);
            float west=read(sx-r,sz)-height,east=read(sx+r,sz)-height;
            float south=read(sx,sz-r)-height,north=read(sx,sz+r)-height;
            float bowl=(west+east+south+north)*.25f;
            float bank=Math.Max(Math.Max(west,east),Math.Max(south,north))/span;
            float grade=MathF.Sqrt(normal.x*normal.x+normal.z*normal.z);
            float shelter=Rise(.06f,1.65f,bowl)/(1+grade*3);
            float ridge=Rise(.08f,1.55f,-bowl);
            float aspect=Math.Clamp(.5f+1.7f*(normal.z*.5f-normal.x*.86f),0,1);
            float soil=Math.Clamp(fertility*.01f,0,1);
            float flow=0;
            if(world.Atlas.Drainage!=null)
            {
                // Interpolate the catchment signal across atlas cell centres.
                const int n=WorldAtlas.Size;
                double x=Math.Clamp(sx*TerrainMap.Spacing/world.CellSize-.5,0,n-1);
                double z=Math.Clamp(sz*TerrainMap.Spacing/world.CellSize-.5,0,n-1);
                int a=Math.Min(n-2,(int)x),b=Math.Min(n-2,(int)z),i=b*n+a;
                float u=(float)(x-a),v=(float)(z-b);
                float Water(int cell)=>Math.Min(1,MathF.Sqrt(world.Atlas.Drainage.Catchment(cell))*.075f);
                flow=(Water(i)*(1-u)+Water(i+1)*u)*(1-v)+(Water(i+n)*(1-u)+Water(i+n+1)*u)*v;
            }
            float damp=.06f+.22f*soil+.14f*flow+.70f*shelter-.20f*ridge-.16f*aspect;
            float dry=.09f+.24f*(1-soil)+.27f*aspect+.47f*ridge-.52f*shelter-.15f*flow;
            damp+=.27f*world.Atlas.Moisture;
            dry-=.23f*world.Atlas.Moisture;
            float loose=Rise(.32f,.94f,bank)*(1-Rise(.38f,.75f,grade))*Rise(.35f,5,bowl);
            float deposit=0;
            double px=sx*TerrainMap.Spacing,pz=sz*TerrainMap.Spacing;
            float margin=world.Shores.Signed(px,pz);
            float distance=Math.Max(0,-margin*(float)world.CellSize);
            if(distance<120)
            {
                var section=world.BankAt(px,pz,out float head);
                float rise=Math.Max(0,height-head);
                float shore=(1-Rise(2,62+45*world.Atlas.Wetlands,distance))*(1-Rise(.4f,4.5f,rise));
                damp=Math.Max(damp,shore);
                dry*=1-shore;
                float inner=Math.Max(0,section.Inside);
                float flat=1-Rise(.045f,.27f,grade);
                float reach=section.Width>0?18+38*inner:14;
                deposit=(1-Rise(2,reach,distance))*(1-Rise(.45f,2.9f,rise))*(.23f+.77f*flat);
            }
            return new Vector4(Math.Clamp(damp,0,1),Math.Clamp(dry,0,1),loose,deposit);
        }
    }
}
