using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class TownView
    {
        readonly List<(TownHome site,Transform node)> workplaces=new();
        readonly Dictionary<IndustryKind,Mesh> industryMeshes=new();

        void AddWorkplace(Workplace workplace)
        {
            var site=workplace.site;
            bool plaza=workplace.kind==IndustryKind.Plaza;
            if(!industryMeshes.TryGetValue(workplace.kind,out var mesh))
                industryMeshes.Add(workplace.kind,mesh=BuildIndustry(plaza,workplace.kind==IndustryKind.Grocery));
            var item=new GameObject(mesh.name,typeof(MeshFilter),typeof(MeshRenderer));
            var node=item.transform;
            node.SetParent(root,false);
            node.localRotation=Quaternion.Euler(0,site.heading,0);
            node.localScale=new Vector3(site.parcel.buildingWidth/(plaza?60:30),1,site.parcel.buildingDepth/(plaza?54:27));
            SetWorkplaceGrade(site,node);
            item.GetComponent<MeshFilter>().sharedMesh=mesh;
            item.GetComponent<MeshRenderer>().sharedMaterial=material;
            workplaces.Add((site,node));
        }

        // The fitted industrial footprint sits on one level pad. Re-seat it on
        // terrain edits without regenerating the shared building geometry.
        void SetWorkplaceGrade(TownHome site,Transform node)
        {
            var rotation=node.localRotation;
            float grade=float.NegativeInfinity;
            for(int z=-1;z<=1;z++)
            for(int x=-1;x<=1;x++)
            {
                var p=rotation*new Vector3(x*site.parcel.buildingWidth*.5f,0,z*site.parcel.buildingDepth*.5f);
                grade=Mathf.Max(grade,map.Height(new MapPoint(site.x+p.x,site.z+p.z)));
            }
            node.localPosition=site.Point.RelativeTo(origin,grade+.12f);
        }

        // Metres in local space with +Z toward the street. Both layouts keep
        // the loading aprons, stacks and towers inside the fitted envelope.
        Mesh BuildIndustry(bool plaza,bool grocery)
        {
            vertices.Clear();colors.Clear();triangles.Clear();
            var box=new PropertyGeometry(Vector3.one,"A090909");
            var cylinder=new PropertyGeometry(Vector3.one,"cA090909");
            var taper=new PropertyGeometry(Vector3.one,"tA090909");
            var cone=new PropertyGeometry(Vector3.one,"pA090909");
            Color brick=new(.67f,.34f,.22f),steel=new(.33f,.44f,.48f),roof=new(.67f,.73f,.72f),
                white=new(.92f,.87f,.73f),gold=new(.95f,.63f,.18f),paving=new(.43f,.44f,.43f);
            Part(box,paving,0,-6.5f,0,plaza?59.8f:29.8f,6.5f,plaza?53.8f:26.8f);
            if(grocery)
            {
                Part(box,paving,0,0,0,29.8f,.12f,26.8f);
                Part(box,white,0,.12f,-3,24,5,17);
                Part(box,steel,0,5.12f,-3,24.4f,.35f,17.4f);
                Part(box,new Color(.20f,.43f,.28f),0,3.8f,5.65f,24,1.4f,.45f);
                for(int i=-2;i<=2;i++)Part(box,Glass,i*4,.4f,5.6f,3.5f,3,.18f);
                Part(box,steel,0,.2f,6.2f,4,3.2f,.8f);
                for(int i=-2;i<=2;i++)Part(box,white,i*5,.13f,9,0.15f,.03f,7);
                Part(box,brick,10,0,-12,6,4,4);
            }
            else if(plaza)
            {
                Hall(-12,-7,24,36,10,5,brick);
                Hall(16,-13,24,24,8,4,steel);
                Part(box,steel,2,5.5f,-19,4,2.5f,4);
                Part(box,brick,-26.5f,0,-10,5,6,28);
                Stack(-26.5f,-19,32);
                Stack(-26.5f,-9,26);
                Office(16,18,24,11,3);
                for(int i=0;i<3;i++)
                {
                    float x=-26+i*6;
                    Part(cylinder,roof,x,0,21,5.4f,12,5.4f);
                    Part(cylinder,steel,x,11.6f,21,5.6f,.4f,5.6f);
                    Part(cone,white,x,12,21,5.6f,1.4f,5.6f);
                }
            }
            else
            {
                Hall(-3,-3,22,18,7,3,brick);
                Part(box,brick,11,0,-8,6,5,9);
                Stack(11,-8,22);
                Office(11,3,6,13,2);
            }
            var mesh=new Mesh{name=grocery?"Grocery store":plaza?"Food processing campus":"Food processor"};
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0);
            return mesh;

            void Part(PropertyGeometry model,Color tint,float x,float y,float z,float width,float height,float depth)
            {
                int start=vertices.Count;
                var location=new Vector3(x,y,z);
                var size=new Vector3(width,height,depth);
                for(int i=0;i<model.Points.Length;i++)
                {
                    vertices.Add(location+Vector3.Scale(model.Points[i],size));
                    colors.Add(model.Tint(i,tint));
                }
                foreach(int index in model.Indices)triangles.Add(start+index);
            }

            void Stack(float x,float z,float height)
            {
                Part(taper,brick,x,4,z,4,height-4,4);
                Part(cylinder,white,x,height-5,z,2.8f,1.2f,2.8f);
                Part(cylinder,white,x,height-2,z,2.4f,1.2f,2.4f);
                Part(cylinder,Glass,x,height,z,2.2f,.4f,2.2f);
            }

            void Office(float x,float z,float width,float depth,int floors)
            {
                float top=floors*3.3f;
                Part(box,white,x,0,z,width,top,depth);
                Part(box,steel,x,top,z,width+.4f,.38f,depth+.4f);
                Part(box,roof,x,top+.38f,z,3,1.1f,2);
                for(int i=0;i<floors;i++)
                    Part(box,Glass,x,1.2f+3.3f*i,z,width-1,1.45f,depth+.1f);
                Part(box,steel,x,0,z+depth*.5f,2,2.8f,.25f);
                Part(box,gold,x,2.8f,z+depth*.5f+.7f,3,.25f,1.6f);
            }

            void Hall(float x,float z,float width,float depth,float height,int bays,Color wall)
            {
                float left=x-width*.5f,right=x+width*.5f,front=z+depth*.5f;
                Part(box,wall,x,0,z,width,height,depth);
                // Repeating sawtooth roof with glazed clerestories and steel frames.
                for(int i=0;i<bays;i++)
                {
                    float near=front-i*depth/bays,far=front-(i+1)*depth/bays;
                    float peak=height+2;
                    Quad(new(left,height,far),new(right,height,far),new(right,peak,near),new(left,peak,near),roof);
                    Quad(new(left,height,near),new(right,height,near),new(right,peak,near),new(left,peak,near),Glass);
                    foreach(float edge in new[]{left,right})
                        Triangle(new(edge,height,far),new(edge,height,near),new(edge,peak,near),wall*.84f);
                    for(int j=0;j<=6;j++)
                        Part(box,steel,left+width*j/6,height,near,.22f,2,.22f);
                    Part(box,white,x,peak,near,width+.3f,.18f,.3f);
                    Part(box,Glass,x,height-2.6f,(near+far)*.5f,width+.12f,1.55f,depth/bays-1);
                }
                Part(box,steel,x,0,front+.6f,width,.8f,1.4f);
                Part(box,gold,x,5,front+.9f,width,.32f,2);
                for(int j=-1;j<=1;j++)
                {
                    float dock=x+j*width*.3f;
                    Part(box,Glass,dock,.8f,front,4.5f,4,.16f);
                    Part(box,roof,dock,.8f,front+.1f,3.9f,3.6f,.1f);
                    foreach(float side in new[]{-2.2f,2.2f})
                        Part(box,gold,dock+side,.02f,front+3.5f,.15f,.04f,4.4f);
                }
            }
        }
    }
}
