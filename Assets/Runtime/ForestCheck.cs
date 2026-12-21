#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Stopwatch=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public static class ForestCheck
    {
        const int Size=ForestPatch.Size;
        const double Unit=TerrainMap.Spacing;

        public static void Verify()
        {
            var sizes=Library();
            VerifyPatch(sizes);
            SampleHabitats();
        }

        static Vector3[] Library()
        {
            const string folder="CountyForest";
            foreach(string name in new[]{"Canopy","Palm","Timber"})
            {
                var material=Resources.Load<Material>(folder+"/"+name);
                Require(material&&material.enableInstancing&&material.mainTexture,"missing instanced material "+name);
                Require(material.FindPass("CrownDepth")==1,"missing canopy depth pass on "+name);
            }
            var bark=Resources.Load<Texture2D>(folder+"/BarkNormal");
            Require(bark&&bark.mipmapCount>1&&bark.wrapMode==TextureWrapMode.Repeat,"missing tiled bark normal map");
            var sizes=new Vector3[128];
            int count=0,maximum=0;
            for(int model=0;model<sizes.Length;model++)
            {
                int previous=int.MaxValue;
                for(int level=0;level<(model<64?4:3);level++)
                {
                    string id=$"MC_{(char)('A'+model/32)}{model/4%8+1:D2}_{model%4+1:D2}_LOD{level}";
                    var mesh=Resources.Load<Mesh>(folder+"/"+id);
                    Require(mesh&&mesh.name==id&&mesh.subMeshCount==1&&mesh.GetTopology(0)==MeshTopology.Triangles&&
                        mesh.bounds.size.sqrMagnitude>0&&mesh.HasVertexAttribute(VertexAttribute.Normal)&&
                        mesh.HasVertexAttribute(VertexAttribute.Color)&&mesh.HasVertexAttribute(VertexAttribute.TexCoord0),
                        "missing mesh or vertex data "+id);
                    int indices=(int)mesh.GetIndexCount(0);
                    Require(indices>0&&indices%3==0&&indices<previous&&indices/3<=2000,"triangle budget or LOD order "+id);
                    if(level==0)sizes[model]=mesh.bounds.size;
                    maximum=Math.Max(maximum,indices/3);
                    previous=indices;
                    count++;
                }
            }
            Require(count==448&&Resources.LoadAll<Mesh>(folder).Length==count,"unexpected forest mesh inventory");
            Debug.Log($"Forest library passed. {count} meshes, heaviest model {maximum} triangles.");
            return sizes;
        }

        static void VerifyPatch(Vector3[] sizes)
        {
            var map=new TerrainMap();
            // Find an inland grove without depending on a particular noise implementation.
            const int mid=TerrainMap.Samples/2;
            ForestPatch original=null;
            for(int i=0;i<256;i++)
            {
                int x=mid+(i%16)*Size*3,z=mid+(i/16)*Size*3;
                if(map.Woodland((x+8)*Unit,(z+8)*Unit)<.65f)continue;
                var patch=new ForestPatch(map,x,z,sizes);
                if(patch.Plants.FindAll(p=>p.Model<64).Count<80)continue;
                original=patch;
                break;
            }
            Require(original!=null,"no inland grove");
            double left=original.X*Unit,bottom=original.Z*Unit;
            MapPoint At(ForestPatch.Plant p)=>new(left+p.Root.x,bottom+p.Root.z);
            var empty=new TerrainMap();
            ForestPatch Grow(int x,int z)=>Task.Run(()=>ForestPatch.Grow(empty,x,z,sizes)).GetAwaiter().GetResult();
            var cached=Grow(original.X,original.Z);
            cached.ApplyLandUse(map,sizes);
            SamePatch(original,cached,"natural grove");
            // Complete the survey before the edit, then apply the current
            // land use on arrival. A visible cached patch must match it too.
            var pending=Grow(original.X,original.Z);
            var target=At(original.Plants.Find(p=>p.Model<64));
            map.BeginStroke();
            map.Dab(target,35,1,2,BrushMode.Flatten,map.Height(target)-4);
            map.EndStroke();
            var cut=original.Plants.FindAll(p=>!map.ForestCleared(At(p)));
            Require(map.ForestCleared(target)&&cut.Count>0&&cut.Count<original.Plants.Count,"invalid clearing");
            var graded=Check(map,cut);
            pending.ApplyLandUse(map,sizes);
            SamePatch(graded,pending,"brush during survey");
            cached.CullOccupied(map);
            SamePatch(graded,cached,"cached brush clearing");
            var reload=new TerrainMap();
            reload.LoadSave(TerrainMap.ParseSave(map.CreateSave(null)));
            var restored=Check(reload,cut);
            // Cross a known surviving root so the road must remove plants.
            // Keep the grading in place to exercise a second compaction.
            double lane=At(cut[cut.Count/2]).Z;
            Require(reload.Roads.Add(new RoadRecord{id=1,type=RoadType.LocalStreet,
                x0=left-50,x1=left+Size*Unit+50,z0=lane,z1=lane,y0=100,y1=100}),"invalid forest road");
            var roadside=new ForestPatch(reload,original.X,original.Z,sizes);
            Require(roadside.Plants.Count>0&&roadside.Plants.Count<restored.Plants.Count,"road missed the grove");
            cached.CullOccupied(reload);
            SamePatch(roadside,cached,"cached road clearing");
            CheckSurvey(reload,roadside,"road after reload");
            Require(map.Undo(),"grade undo failed");
            CheckSurvey(map,Check(map,original.Plants),"undo");

            // One orchard crosses a patch boundary. Both halves use the field's
            // absolute row coordinates and cannot duplicate an edge tree.
            var box=new FarmBounds(left,bottom,left+2*Size*Unit,bottom+Size*Unit);
            var field=new FarmParcel{id=1,land=FarmLand.Orchard,rowAngle=.71f,
                rings=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(box))};
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=left-50,z=bottom-50,parcels=new[]{field}});
            pending.CullOccupied(map);
            Require(pending.Plants.Count==0&&pending.Stands.Count==0,"wild plants survived orchard conversion");
            double a=FarmFieldMask.RowAngle(field)*(2*Math.PI/255)-Math.PI,u=Math.Cos(a),v=Math.Sin(a);
            var rows=new HashSet<(double,double)>();
            for(int i=0;i<2;i++)
            {
                var orchard=new ForestPatch(map,original.X+i*Size,original.Z,sizes);
                Require(orchard.Plants.Count>100,"empty orchard patch");
                var planted=CheckSurvey(map,orchard,"orchard rows");
                planted.CullOccupied(map);
                SamePatch(orchard,planted,"unchanged orchard");
                foreach(var plant in orchard.Plants)
                {
                    double x=orchard.X*Unit+plant.Root.x,z=orchard.Z*Unit+plant.Root.z;
                    double col=(x*u+z*v)/12,row=(z*u-x*v)/12;
                    Require(plant.Model/4==7&&Math.Abs(col-Math.Round(col))<.00001&&
                        Math.Abs(row-Math.Round(row))<.00001&&rows.Add((Math.Round(col),Math.Round(row))),
                        "displaced, duplicate or wild tree in orchard");
                }
            }
            Debug.Log($"Forest patch passed. {original.Plants.Count} plants, {cut.Count} after grading and reload, "+
                $"{rows.Count} orchard trees across two patches.");

            ForestPatch CheckSurvey(TerrainMap m,ForestPatch expected,string reason)
            {
                var patch=Grow(expected.X,expected.Z);
                patch.ApplyLandUse(m,sizes);
                SamePatch(expected,patch,reason);
                return patch;
            }

            ForestPatch Check(TerrainMap m,List<ForestPatch.Plant> expected)
            {
                var patch=new ForestPatch(m,original.X,original.Z,sizes);
                var actual=patch.Plants;
                Require(actual.Count==expected.Count,"clearing changed size");
                for(int i=0;i<actual.Count;i++)
                {
                    var p=actual[i];var q=expected[i];
                    Require(p.Model==q.Model&&p.Root.Equals(q.Root)&&p.Scale.Equals(q.Scale)&&p.Turn.Equals(q.Turn),
                        "surviving plant changed identity");
                }
                return patch;
            }
        }

        static void SamePatch(ForestPatch expected,ForestPatch actual,string reason)
        {
            Require(expected.X==actual.X&&expected.Z==actual.Z&&expected.Plants.Count==actual.Plants.Count&&
                expected.Stands.Count==actual.Stands.Count,reason+" changed patch or counts");
            for(int i=0;i<expected.Plants.Count;i++)
            {
                var a=expected.Plants[i];var b=actual.Plants[i];
                Require(a.Model==b.Model&&a.Root.Equals(b.Root)&&a.Scale.Equals(b.Scale)&&
                    a.Turn.Equals(b.Turn)&&a.Span==b.Span,reason+" changed plant "+i);
            }
            for(int i=0;i<expected.Stands.Count;i++)
            {
                var a=expected.Stands[i];var b=actual.Stands[i];
                Require(a.Start==b.Start&&a.End==b.End&&a.Switch==b.Switch,reason+" changed stand "+i);
            }
        }

        // Synthetic CPU selection only. No terrain queries, mesh submission or GPU timing.
        static void SampleHabitats()
        {
            const int width=1536,height=1024,split=1280;
            int dense=0,sparse=0;
            var dry=new Vector4(0,.9f,0,0);
            var slope=new Vector3(-.30f,1,.15f).normalized;
            var timer=Stopwatch.StartNew();
            for(int z=0;z<height;z++)
            for(int x=0;x<width;x++)
            {
                bool woods=x<split;
                var sample=ForestHabitat.Sample(81743,(x+.5)*Unit,(z+.5)*Unit,woods?1:.23f,300,
                    woods?Vector3.up:slope,woods?default:dry,false);
                uint seed=(uint)(z*width+x);
                if(FarmPlotGeometry.Roll(seed)>=sample.Density)continue;
                Require((uint)sample.Tree(seed)<64,"invalid tree model");
                if(woods)dense++;else sparse++;
            }
            timer.Stop();
            Require(dense>1000000&&sparse>0&&sparse<(width-split)*height/4,"forest and scrub lost their density contrast");
            Debug.Log($"Forest habitat CPU selection passed in {timer.ElapsedMilliseconds} ms. "+
                $"{width*height} synthetic candidates, {dense}/{split*height} dense and {sparse}/{(width-split)*height} dry.");
        }

        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Forest: "+message);
        }
    }
}
#endif
