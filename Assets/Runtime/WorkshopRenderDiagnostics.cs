using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace ProjectCounty.Foundation
{
    internal static class WorkshopRenderDiagnostics
    {
        static readonly int DiagnosticMode=Shader.PropertyToID("_CountyDiagnosticMode");

        [Serializable]
        public sealed class State
        {
            public string terrainLegend="Blue = lower tile level, green = higher tile level, pink edge = pending rebuild, gold edge = rebuilt this frame.";
            public string waterLegend="Cyan to blue = shallow to deep base water. Gold to magenta = shallow to deep simulated water. Pale lines = simulated tile boundaries. Terrain depth occlusion is disabled for this view.";
            public string roadLegend="White plus = start or free hover anchor. Cyan plus = valid end or snapped anchor. Red plus = rejected end. Gold plus = end with warning or unpaved join. Magenta plus = paved junction.";
            public TerrainState terrain;
            public WaterState water;
            public RoadState roads;
        }

        [Serializable]
        public sealed class TerrainState
        {
            public string shader,staticWaterShader;
            public double sampleSpacingMeters;
            public int maximumLevel,activeTiles,tilesInFrustum,meshesBuiltThisFrame,pendingTopologyMeshes;
            public int cachedForestPatches,pendingForestPatches,treeInstances,canopyCrowns,forestTriangles,forestDraws;
            public int forestShadowCasters,forestShadowTriangles;
            public LandTile[] tiles;
        }

        [Serializable]
        public struct LandTile
        {
            public int sampleX,sampleZ,level,step,staticWaterVertices,southStep,eastStep,northStep,westStep;
            public double sizeMeters;
            public bool coast,lake,pendingHeightRebuild,rebuiltThisFrame,pendingTreeRebuild;
        }

        [Serializable]
        public sealed class WaterState
        {
            public string shader;
            public bool streamingEnabled,maskRefreshPending;
            public int maskTileX,maskTileZ,maskTileSpan,atlasCapacity,cellsPerSide,cachedTiles,tilesInFrustum,pendingUploads;
            public double tileMeters;
            public WaterTile[] tiles;
        }

        [Serializable]
        public struct WaterTile
        {
            public int x,z,atlasSlot,wetCells;
            public float maxTargetCoverage,uploadAgeSeconds;
            public bool pendingUpload;
        }

        [Serializable]
        public sealed class RoadState
        {
            public string roadShader,guideShader,previewKind,previewRoadType,placementMessage;
            public bool previewVisible,anchorSnapped,previewAccepted,previewWarning;
            public int roadMeshes,junctionMeshes,regionalRoadMeshes;
            public double anchorX,anchorZ,startX,startZ,endX,endZ;
            public float previewLengthMeters,previewGradePercent,previewTurnDegrees;
            public RoadJunction[] junctions;
        }

        [Serializable]
        public struct RoadJunction
        {
            public double x,z;
            public float elevation,gradingRadiusMeters;
            public int arms;
            public bool paved;
        }

        internal static State Snapshot(TerrainTiles tiles,WaterView water,RoadView roads,Camera camera,string roadWarning=null)
        {
            Plane[] frustum=GeometryUtility.CalculateFrustumPlanes(camera);
            return new State {
                terrain=tiles.DiagnosticState(frustum),water=water.DiagnosticState(frustum),
                roads=roads.DiagnosticState(roadWarning)
            };
        }

        internal static Texture2D Render(Camera camera,int width,int height,string tool,TerrainTiles tiles,
            WaterView water,RoadView roads)
        {
            bool road=tool?.StartsWith("Road",StringComparison.OrdinalIgnoreCase)==true;
            bool wet=tool?.StartsWith("Water",StringComparison.OrdinalIgnoreCase)==true;
            bool land=!road&&!wet;
            var previousTarget=camera.targetTexture;
            var previousActive=RenderTexture.active;
            int previousMask=camera.cullingMask;
            float previousMode=Shader.GetGlobalFloat(DiagnosticMode);
            var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            Texture2D result=null;
            try
            {
                Shader.SetGlobalFloat(DiagnosticMode,road?3:wet?2:1);
                if(land)tiles.SetDiagnosticTints(true);
                if(wet)
                {
                    tiles.SetDiagnosticWaterDepthTest((int)CompareFunction.Always);
                    water.SetDiagnosticDepthTest((int)CompareFunction.Always);
                }
                if(!road)camera.cullingMask=previousMask&~(1<<WorkshopCapture.OverlayLayer);
                camera.targetTexture=target;
                camera.Render();
                camera.targetTexture=previousTarget;
                RenderTexture.active=target;
                if(road)
                {
                    GL.PushMatrix();
                    try
                    {
                        GL.LoadPixelMatrix(0,width,0,height);
                        roads.DrawDiagnosticMarkers(camera,width,height);
                    }
                    finally {GL.PopMatrix();}
                }
                result=new Texture2D(width,height,TextureFormat.RGBA32,false);
                result.ReadPixels(new Rect(0,0,width,height),0,0);
                return result;
            }
            catch
            {
                if(result)Object.Destroy(result);
                throw;
            }
            finally
            {
                camera.targetTexture=previousTarget;
                camera.cullingMask=previousMask;
                Shader.SetGlobalFloat(DiagnosticMode,previousMode);
                RenderTexture.active=previousActive;
                RenderTexture.ReleaseTemporary(target);
                if(land)tiles.SetDiagnosticTints(false);
                if(wet)
                {
                    tiles.SetDiagnosticWaterDepthTest((int)CompareFunction.LessEqual);
                    water.SetDiagnosticDepthTest((int)CompareFunction.LessEqual);
                }
            }
        }
    }
}
