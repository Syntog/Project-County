using System;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Metres from the centre of the full reservation, local +Z towards the street.
    // Width and depth enclose all three meshes. The pivot is at the ground plane.
    internal sealed class RanchSpec
    {
        internal readonly string Name;
        internal readonly int Stories;
        internal readonly float Width,Depth,CenterZ,WalkX,WalkZ,DriveX,DriveZ,DriveWidth;
        internal readonly Vector2[] Walls;

        internal RanchSpec(string name,float width,float depth,float centerZ,
            float walkX,float walkZ,float driveX,float driveZ,float driveWidth,int stories,params Vector2[] walls)
        {
            Name=name;Width=width;Depth=depth;CenterZ=centerZ;Stories=stories;
            WalkX=walkX;WalkZ=walkZ-centerZ;
            DriveX=driveX;DriveZ=driveZ-centerZ;DriveWidth=driveWidth;
            Walls=walls;
            for(int i=0;i<walls.Length;i++)walls[i].y-=centerZ;
        }
    }

    // Append only. ID zero is the existing procedural building, including pre-ranch saves.
    // Fitting runs on survey threads, so this table never loads Unity resources.
    internal static partial class RanchCatalog
    {
        static readonly RanchSpec[] Houses=Build();

        static RanchSpec[] Build()
        {
            var originals=OriginalRanches();
            var additions=SuburbanHouses();
            var all=new RanchSpec[originals.Length+additions.Length];
            originals.CopyTo(all,0);
            additions.CopyTo(all,originals.Length);
            return all;
        }

        static RanchSpec[] OriginalRanches()=>new RanchSpec[]{
            new("Wrenfield",14.038f,13.231f,-0.4975f,0.647f,5.887f,0f,0f,0f,1,
                new(6.4f,3.8f),new(2.24f,3.8f),new(2.24f,2.98f),new(-1.2f,2.98f),new(-1.2f,5.4f),new(-6.4f,5.4f),new(-6.4f,-5.4f),new(6.4f,-5.4f)),
            new("Briarwood",18.438002f,14.811f,-0.5575f,-1.05f,5.53f,-6.3f,6.25f,3.54f,1,
                new(8.6f,3f),new(-4f,3f),new(-4f,6.25f),new(-8.6f,6.25f),new(-8.6f,-6.25f),new(8.6f,-6.25f)),
            new("Fairhaven",21.838002f,14.173f,0.3735f,0f,7.46f,0f,0f,0f,1,
                new(10.3f,5f),new(-10.3f,5f),new(-10.3f,-5f),new(10.3f,-5f)),
            new("Meadowlark",17.43f,13.3485f,-0.06425f,0f,6.61f,0f,0f,0f,1,
                new(8.2f,3.95f),new(-8.2f,3.95f),new(-8.2f,-5.2f),new(8.2f,-5.2f)),
            new("Redstone",21.088f,13.9685f,-0.35425f,0.9f,5.08f,6.55f,6.1f,6.35f,1,
                new(9.95f,6.1f),new(3.15f,6.1f),new(3.15f,3.8f),new(-9.95f,3.8f),new(-9.95f,-5.8f),new(9.95f,-5.8f)),
            new("Clearwater",19.188f,13.3185f,-0.47925f,-0.6f,6.18f,-7f,5.6f,3.3f,1,
                new(9f,4.8f),new(0.6f,4.8f),new(0.6f,3.5f),new(-5f,3.5f),new(-5f,5.6f),new(-9f,5.6f),new(-9f,-5.6f),new(9f,-5.6f)),
            new("Highridge",22.904304f,14.757f,-0.401f,-0.418f,5.497f,6.025f,6.34f,9.72f,1,
                new(10.925f,6.34f),new(1.125f,6.34f),new(1.125f,3.14f),new(-4.955f,3.14f),new(-4.955f,5.59f),new(-10.925f,5.59f),new(-10.925f,-6.1f),new(10.925f,-6.1f)),
            new("Juniper",17.246f,13.615501f,-0.4352505f,-0.123f,5.414f,5.766f,5.7745f,3.43f,1,
                new(8.004f,5.7745f),new(3.528f,5.7745f),new(3.528f,3.18f),new(-1.912f,3.18f),new(-1.912f,4.865f),new(-8.004f,4.865f),new(-8.004f,-5.53f),new(8.004f,-5.53f)),
            new("Cottonwood",19.900596f,14.412f,-0.4665f,0f,5.977f,0f,0f,0f,1,
                new(9.42f,6.102f),new(4.25f,6.102f),new(4.25f,3.378f),new(-4.25f,3.378f),new(-4.25f,6.102f),new(-9.42f,6.102f),new(-9.42f,-5.993f),new(9.42f,-5.993f)),
            new("Foxglove",21.174472f,15.144f,-0.2875f,-1.613f,5.919f,-6.764f,6.647f,6.041f,1,
                new(10.06f,5.803f),new(3.164f,5.803f),new(3.164f,3.651f),new(-3.468f,3.651f),new(-3.468f,6.647f),new(-10.06f,6.647f),new(-10.06f,-6.08f),new(10.06f,-6.08f)),
        };
        internal static int Count=>Houses.Length;
        internal static RanchSpec Get(int id)=>id>0&&id<=Count?Houses[id-1]:null;

        internal const float SideClearance=1.5f; // 0.75 m beyond each outer eave.
        internal static float Setback(float depth)=>Math.Min(5,depth*.14f);

        internal static int Select(double x,double z,float frontage,float depth,int exclude=0,double? lotAcres=null)
        {
            float availableDepth=depth-Setback(depth);
            // Give broad lots a preference for wider homes without stretching
            // any mesh. Cap the preference near the widest available design.
            float targetWidth=Math.Min(22,frontage*.72f);
            // M01–M08 (save IDs 35–42) favor compact sites. Taper their
            // weight from full at a tenth acre to zero at four tenths.
            float acres=(float)(lotAcres??frontage*depth/4046.8564);
            float mobileWeight=Math.Clamp((.4f-acres)/.3f,0,1);
            uint seed=unchecked((uint)Math.Round(x*100)*73856093u^(uint)Math.Round(z*100)*19349663u^
                (uint)exclude*0x85ebca6bu);
            // One weighted reservoir per site. No allocation or shared random
            // state, so a worker and a live survey agree on the same property.
            int choice=0;
            float total=0;
            for(int i=0;i<Houses.Length;i++)
            {
                var r=Houses[i];
                int id=i+1;
                if(id==exclude||r.Width+SideClearance>frontage||r.Depth>availableDepth)continue;
                float span=Math.Min(1,r.Width/targetWidth);
                float weight=.12f+.88f*span*span;
                if(id is >=35 and <=42)weight*=mobileWeight;
                total+=weight;
                seed=unchecked(seed+0x9e3779b9u);
                if(FarmPlotGeometry.Roll(seed)*total<weight)choice=id;
            }
            return choice;
        }
    }
}
