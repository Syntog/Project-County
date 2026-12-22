using System.Collections.Generic;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    // Use the same ground coordinates and material as the land survey. Only
    // a new municipal catalog requires rebuilding the spatial index.
    [RequireComponent(typeof(Camera))]
    public sealed class CityPhaseOverlay : MonoBehaviour
    {
        const int GridSize=64;
        TerrainMap map;
        const string Keyword="COUNTY_CITY_PHASES";
        Material material;
        JurisdictionMap catalog;
        ComputeBuffer cells,indices,cities,edges,phaseRanges,phaseValues;
        int phaseRevision=-1;
        internal MapPoint Origin { get; set; }

        internal void Initialize(TerrainMap terrain,Material ground)
        {
            enabled=false;
            map=terrain;
            material=ground;
        }

        void OnPreCull()
        {
            if(!material)return;
            if(!material.IsKeywordEnabled(Keyword))material.EnableKeyword(Keyword);
            if(catalog!=map.Jurisdictions)IndexCities(map.Jurisdictions);
            if(phaseRevision!=map.Towns.PhaseRevision)UploadActivity();
        }

        void OnDisable()
        {
            if(material)material.DisableKeyword(Keyword);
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
            material.SetInt("_GridSize",GridSize);
            material.SetVector("_PhaseShape",new Vector4(JurisdictionMap.Area.PhaseLobe2,JurisdictionMap.Area.PhaseLobe3,
                JurisdictionMap.Area.PhaseCoreBoost,JurisdictionMap.Area.PhaseTransitionEnd));
            material.SetVector("_PhaseCore",new Vector4(JurisdictionMap.Area.PhaseCoreStart,JurisdictionMap.Area.PhaseCoreEnd,0,0));
            catalog=next;
            phaseRevision=-1;
        }

        void UploadActivity()
        {
            var ranges=new List<Vector3Int>();
            var values=new List<float>();
            foreach(var city in catalog.Areas)
            {
                if(!city.IsCity)continue;
                var field=city.LocalActivity?.Field;
                ranges.Add(new Vector3Int(values.Count,field?.Width??0,field?.Height??0));
                if(field!=null)values.AddRange(field.Values);
            }
            Upload(ref phaseRanges,"_PhaseRanges",ranges.ToArray(),12);
            Upload(ref phaseValues,"_PhaseValues",values.ToArray(),4);
            phaseRevision=map.Towns.PhaseRevision;
        }

        int Cell(double value)=>Mathf.Clamp((int)(value*GridSize/map.ExtentMetres),0,GridSize-1);

        void Upload<T>(ref ComputeBuffer buffer,string property,T[] data,int stride) where T:struct
        {
            if(buffer==null||buffer.count<data.Length)
            {
                buffer?.Release();
                buffer=new ComputeBuffer(Mathf.Max(data.Length,1),stride);
            }
            if(data.Length>0)buffer.SetData(data);
            material.SetBuffer(property,buffer);
        }

        void OnDestroy()
        {
            cells?.Release();indices?.Release();cities?.Release();edges?.Release();
            phaseRanges?.Release();phaseValues?.Release();
        }
    }
}
