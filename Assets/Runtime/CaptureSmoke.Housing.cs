#if COUNTY_CAPTURE_SMOKE
using System;
using System.IO;
using UnityEngine;

namespace ProjectCounty.Foundation
{
    public sealed partial class CaptureSmoke
    {
        // Isolate the building meshes from the terrain and the simulation so
        // this test measures LOD selection and geometry, not game frame rate.
        static void HousingScaleSmoke()
        {
            const int columns=100,rows=50,width=1920,height=1080,layer=31;
            var root=new GameObject("Housing scale check");
            var previous=RenderTexture.active;
            var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
            var view=new GameObject("Overhead view");
            view.transform.SetParent(root.transform,false);
            var camera=view.AddComponent<Camera>();
            camera.enabled=false;
            try
            {
                var prefabs=new GameObject[RanchCatalog.Count];
                for(int i=0;i<prefabs.Length;i++)prefabs[i]=HousingCheck.Prefab(i+1);
                var houses=new LODGroup[columns*rows];
                int triangles=0;
                for(int i=0;i<houses.Length;i++)
                {
                    int row=i/columns,column=i%columns;
                    var point=new Vector3((column+.5f-columns/2)*26,0,(row+.5f-rows/2)*20);
                    var house=Instantiate(prefabs[i%prefabs.Length],point,Quaternion.Euler(0,(row%2)*180,0),root.transform);
                    var group=houses[i]=house.GetComponent<LODGroup>();
                    foreach(var renderer in house.GetComponentsInChildren<MeshRenderer>())renderer.gameObject.layer=layer;
                    var far=group.GetLODs()[2].renderers[0];
                    var mesh=far.GetComponent<MeshFilter>().sharedMesh;
                    if(!far.sharedMaterial.shader.isSupported||mesh.subMeshCount!=1||mesh.GetIndexCount(0)>96*3)
                        throw new InvalidOperationException("City detail failed for "+house.name);
                    triangles+=(int)mesh.GetIndexCount(0)/3;
                }

                camera.transform.SetPositionAndRotation(new Vector3(0,1800,0),Quaternion.Euler(90,0,0));
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.385f,.484f,.283f);
                camera.aspect=(float)width/height;camera.fieldOfView=49;
                camera.farClipPlane=4000;camera.cullingMask=1<<layer;
                camera.useOcclusionCulling=false;camera.allowHDR=false;camera.allowMSAA=false;
                camera.targetTexture=target;
                Color32[] Render()
                {
                    camera.Render();
                    RenderTexture.active=target;
                    image.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    image.Apply(false);
                    return image.GetPixels32();
                }
                camera.Render();
                var automatic=Render();
                var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"..",".."));
                File.WriteAllBytes(Path.Combine(folder,"housing-5000.png"),image.EncodeToPNG());
                int visible=0;
                foreach(var group in houses)
                {
                    var center=camera.WorldToScreenPoint(group.transform.position);
                    int x=(int)center.x,y=(int)center.y;
                    if(x<2||x>=width-2||y<2||y>=height-2)throw new InvalidOperationException("House outside image.");
                    bool drawn=false;
                    for(int row=y-2;row<=y+2;row++)
                    for(int col=x-2;col<=x+2;col++)
                        drawn|=!automatic[row*width+col].Equals(automatic[0]);
                    if(drawn)visible++;
                    group.ForceLOD(2);
                }
                var forced=Render();
                int changed=0;
                for(int i=0;i<forced.Length;i++)if(!forced[i].Equals(automatic[i]))changed++;
                Debug.Log($"Housing scale: {prefabs.Length} designs, {visible}/{houses.Length} visible, "+
                    $"{triangles} city triangles, {changed} pixels changed forcing LOD2, LOD bias {QualitySettings.lodBias}.");
                if(visible!=houses.Length||changed!=0)
                    throw new InvalidOperationException("Automatic city view differs from the expected visible houses at LOD2.");
            }
            finally
            {
                camera.targetTexture=null;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(target);
                Destroy(image);
                Destroy(root);
            }
        }
    }
}
#endif
