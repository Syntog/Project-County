#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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
            }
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
            var target=At(original.Plants.Find(p=>p.Model<64));
            map.BeginStroke();
            map.Dab(target,35,1,2,BrushMode.Flatten,map.Height(target)-4);
            map.EndStroke();
            var cut=original.Plants.FindAll(p=>!map.ForestCleared(At(p)));
            Require(map.ForestCleared(target)&&cut.Count>0&&cut.Count<original.Plants.Count,"invalid clearing");
            Check(map,cut);
            var reload=new TerrainMap();
            reload.LoadSave(TerrainMap.ParseSave(map.CreateSave(null)));
            Check(reload,cut);
            Require(map.Undo(),"grade undo failed");
            Check(map,original.Plants);

            // One orchard crosses a patch boundary. Both halves use the field's
            // absolute row coordinates and cannot duplicate an edge tree.
            var box=new FarmBounds(left,bottom,left+2*Size*Unit,bottom+Size*Unit);
            var field=new FarmParcel{id=1,land=FarmLand.Orchard,rowAngle=.71f,
                rings=FarmPlotGeometry.Rings(FarmPlotGeometry.Box(box))};
            map.Farms.Receive(new FarmRecord{id=1,accessRoad=1,x=left-50,z=bottom-50,parcels=new[]{field}});
            double a=FarmFieldMask.RowAngle(field)*(2*Math.PI/255)-Math.PI,u=Math.Cos(a),v=Math.Sin(a);
            var rows=new HashSet<(double,double)>();
            for(int i=0;i<2;i++)
            {
                var orchard=new ForestPatch(map,original.X+i*Size,original.Z,sizes);
                Require(orchard.Plants.Count>100,"empty orchard patch");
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

            void Check(TerrainMap m,List<ForestPatch.Plant> expected)
            {
                var actual=new ForestPatch(m,original.X,original.Z,sizes).Plants;
                Require(actual.Count==expected.Count,"clearing changed size");
                for(int i=0;i<actual.Count;i++)
                {
                    var p=actual[i];var q=expected[i];
                    Require(p.Model==q.Model&&p.Root.Equals(q.Root)&&p.Scale.Equals(q.Scale)&&p.Turn.Equals(q.Turn),
                        "surviving plant changed identity");
                }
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
