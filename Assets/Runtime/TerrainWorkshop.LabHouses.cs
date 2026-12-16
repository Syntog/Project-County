using System.Collections.Generic;
using UnityEngine;
using Timer=System.Diagnostics.Stopwatch;

namespace ProjectCounty.Foundation
{
    public sealed partial class TerrainWorkshop
    {
        int LabHousesBuilt=>townView?.LabHousesBuilt??0;
        void UpdateLabHouses(TownSimulation.Block preview)=>townView.UpdateLabHouses(preview,origin);
        void ClearLabHouses()=>townView?.ClearLabHouses();
    }

    public sealed partial class TownView
    {
        TownSimulation.Block labBlock;
        Transform labRoot;
        readonly List<Mesh> labMeshes=new();
        internal int LabHousesBuilt {get;private set;}

        // A new completed trial owns a fresh block. Its claims only supply the
        // yard geometry to House and never enter the live parcel or mesh indices.
        internal void UpdateLabHouses(TownSimulation.Block preview,MapPoint next)
        {
            if(preview==null||!preview.Ready||preview.Lots.Count==0)
            {
                ClearLabHouses();
                return;
            }
            if(preview!=labBlock)
            {
                ClearLabHouses();
                labBlock=preview;
                labRoot=new GameObject("Block lab preview").transform;
                labRoot.SetParent(root,false);
                labRoot.gameObject.layer=WorkshopCapture.OverlayLayer;
            }
            var center=preview.Lots[0].home.Point;
            var offset=center.RelativeTo(next);
            if(labRoot.localPosition!=offset)labRoot.localPosition=offset;
            if(LabHousesBuilt>=preview.Lots.Count)return;

            // Submit a single, time-limited batch each frame. Its vertices go
            // straight to the mesh as these lots cannot be individually upgraded.
            long until=Timer.GetTimestamp()+Timer.Frequency/500;
            var batch=new BuildingChunk();
            vertices.Clear();colors.Clear();triangles.Clear();
            for(int slot=0;slot<BuildingsPerMesh&&LabHousesBuilt<preview.Lots.Count;slot++)
            {
                var home=preview.Lots[LabHousesBuilt].home;
                House(home,center,LabHousesBuilt,new TownSimulation.Claim(home),labRoot,batch,slot,null);
                if(batch.Ranches[slot].node)SetPreviewLayer(batch.Ranches[slot].node);
                LabHousesBuilt++;
                if(Timer.GetTimestamp()>=until)break;
            }
            UploadHomes(batch,labRoot,labMeshes.Count+1);
            batch.Filter.gameObject.layer=WorkshopCapture.OverlayLayer;
            labMeshes.Add(batch.Filter.sharedMesh);

            // The clean pass of a split screenshot should still show the real map.
            static void SetPreviewLayer(Transform node)
            {
                node.gameObject.layer=WorkshopCapture.OverlayLayer;
                for(int i=0;i<node.childCount;i++)SetPreviewLayer(node.GetChild(i));
            }
        }

        internal void ClearLabHouses()
        {
            if(labBlock==null)return;
            if(labRoot)
            {
                labRoot.gameObject.SetActive(false);
                Object.Destroy(labRoot.gameObject);
            }
            foreach(var mesh in labMeshes)Object.Destroy(mesh);
            labMeshes.Clear();
            labBlock=null;labRoot=null;LabHousesBuilt=0;
        }
    }
}
