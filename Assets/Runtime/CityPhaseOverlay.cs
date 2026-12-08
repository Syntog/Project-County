using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // The index changes only when the municipal catalog changes. Each screen
    // pixel examines the handful of cities in its map cell.
    [RequireComponent(typeof(Camera))]
    public sealed class CityPhaseOverlay : MonoBehaviour
    {
        const int GridSize=64;
        TerrainMap map;
        Camera view;
        Material material;
        JurisdictionMap catalog;
        ComputeBuffer cells,indices,cities,edges;
        bool requestedDepth;
        internal MapPoint Origin { get; set; }

        internal void Initialize(TerrainMap terrain,Camera cameraView)
        {
            enabled=false;
            map=terrain;
            view=cameraView;
        }

        void OnEnable()
        {
            if(!view)return;
            requestedDepth=(view.depthTextureMode&DepthTextureMode.Depth)==0;
            view.depthTextureMode|=DepthTextureMode.Depth;
        }

        void OnDisable()
        {
            if(view&&requestedDepth)view.depthTextureMode&=~DepthTextureMode.Depth;
            requestedDepth=false;
        }

        void OnRenderImage(RenderTexture source,RenderTexture destination)
        {
            if(!material)material=new Material(Resources.Load<Shader>("CountyCityPhases"));
            if(catalog!=map.Jurisdictions)IndexCities(map.Jurisdictions);
            float slope=Mathf.Tan(view.fieldOfView*Mathf.Deg2Rad*.5f);
            material.SetVector("_Right",view.transform.right*(slope*view.aspect));
            material.SetVector("_Up",view.transform.up*slope);
            material.SetVector("_Forward",view.transform.forward);
            var eye=view.transform.position;
            material.SetVector("_MapEye",new Vector4((float)(Origin.X+eye.x),eye.y,(float)(Origin.Z+eye.z),0));
            Graphics.Blit(source,destination,material);
        }

        void IndexCities(JurisdictionMap next)
        {
            var buckets=new List<int>[GridSize*GridSize];
            var records=new List<Vector4>();
            var vertices=new List<Vector2>();
            foreach(var city in next.Areas)
            {
                if(!city.IsCity)continue;
                int index=records.Count/3;
                records.Add(new Vector4((float)city.minX,(float)city.minZ,(float)city.maxX,(float)city.maxZ));
                records.Add(new Vector4((float)city.Label.X,(float)city.Label.Z,city.PhaseAngle,0));
                records.Add(new Vector4(vertices.Count,city.Perimeter.Count-1,0,0));
                foreach(var vertex in city.Perimeter)
                    vertices.Add(new Vector2((float)(vertex.X-city.Label.X),(float)(vertex.Z-city.Label.Z)));
                int east=Cell(city.maxX),north=Cell(city.maxZ);
                for(int z=Cell(city.minZ);z<=north;z++)
                for(int x=Cell(city.minX);x<=east;x++)
                    (buckets[z*GridSize+x]??=new List<int>()).Add(index);
            }
            var ranges=new Vector2Int[buckets.Length];
            var members=new List<int>();
            for(int i=0;i<ranges.Length;i++)
            {
                var bucket=buckets[i];
                ranges[i]=new Vector2Int(members.Count,bucket?.Count??0);
                if(bucket!=null)members.AddRange(bucket);
            }
            Upload(ref cells,"_Cells",ranges,8);
            Upload(ref indices,"_Members",members.ToArray(),4);
            Upload(ref cities,"_Cities",records.ToArray(),16);
            Upload(ref edges,"_Vertices",vertices.ToArray(),8);
            material.SetFloat("_MapExtent",(float)TerrainMap.Extent);
            material.SetInt("_GridSize",GridSize);
            material.SetVector("_PhaseLobes",new Vector4(JurisdictionMap.Area.PhaseLobe2,JurisdictionMap.Area.PhaseLobe3,0,0));
            catalog=next;
        }

        static int Cell(double value)=>Mathf.Clamp((int)(value*GridSize/TerrainMap.Extent),0,GridSize-1);

        void Upload<T>(ref ComputeBuffer buffer,string property,T[] data,int stride) where T:struct
        {
            buffer?.Release();
            buffer=new ComputeBuffer(Mathf.Max(data.Length,1),stride);
            if(data.Length>0)buffer.SetData(data);
            material.SetBuffer(property,buffer);
        }

        void OnDestroy()
        {
            cells?.Release();indices?.Release();cities?.Release();edges?.Release();
            if(material)Destroy(material);
        }
    }
}
