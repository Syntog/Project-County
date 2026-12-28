using System.Collections.Generic;

namespace ProjectCounty.Foundation
{
    // The controller works in the map's absolute metre coordinates. The renderer
    // subtracts the centre before converting to Unreal centimetres.
    public sealed class Order
    {
        public string action="", kind="", name="", seed="", saveRoot="", overlay="";
        public double x,y,x2,y2,radius,value,dt,cx,cy,span,yaw;
        // Zero is a level horizon. An omitted angle leaves the camera alone.
        public double? pitch;
        public int grid;
        public int speed,resumeSpeed=1;
        public bool horizon;
        public bool partition;
        public bool layerUpdates;
        public int layerBase;
        public string layers="";
        public double lift,spacing;
        public int continuation;
        public int townId,municipalRevision;
        public int startingHouseholds;
        public bool dragging;
    }

    public sealed class Shape
    {
        public string type="";
        public double x,y,z,x2,y2,z2,width,depth,height,yaw;
        public int color;
    }

    public sealed class Snapshot
    {
        public bool ok=true,autofarms,rural;
        // Opt-in native clients keep the last complete map. A layer-only
        // response replaces its overlay suffix and analysis pixels together.
        internal bool incrementalLayers;
        public bool layerOnly,moreLayers;
        public int layerBase,layerStart;
        public string status="",detail="",seed="",name="",region="",network="";
        public double cx,cy,span,extent,seconds,yaw,pitch;
        // The native frame may cover more land than the player's view.
        public double cameraX,cameraY,cameraSpan;
        public int grid,population,jobs,towns,farms,roads;
        public int speed,resumeSpeed=1;
        public string[] saves=[];
        public string[] saveDetails=[];
        public string location="",layers="";
        public string mapTitle="";
        public bool undo,redo;
        public double roadX,roadY;
        public int roadId;
        public float[] heights=[],water=[];
        internal float[] riverDisplay;
        public float[] RenderWater=>riverDisplay??water;
        public int[] colors=[];
        // Optional straight-alpha ARGB tile, sampled independently of the ground.
        public int[] analysis=[];
        public bool naturalView;
        public double horizonScale;
        public float[] horizonHeights=[],horizonWater=[],horizonGroves=[];
        public int[] horizonColors=[];
        // Four little-endian words per TL8 site. The horizon uses the same
        // shader inputs as the editable tile. Neither plane is save data.
        public uint[] labSurface=[],labHorizon=[];
        public List<Shape> shapes=new();
        internal Snapshot WithStatus(string message,bool success=true)
        {
            var copy=(Snapshot)MemberwiseClone();
            copy.status=message;
            copy.ok=success;
            return copy;
        }
    }
}
