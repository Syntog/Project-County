using System.Collections.Generic;
using Street=ProjectCounty.Foundation.RoadNetwork.Path;

namespace ProjectCounty.Foundation;

internal sealed partial class RoadBlocks
{
    Dictionary<(Street street,RoadNetwork.Junction start,RoadNetwork.Junction end),Face> previousFaces;

    internal void Prepare(List<TownSimulation.Block> previous,List<FarmBounds> changes)
    {
        previousFaces=new();
        foreach(var b in previous)
        {
            var f=b.Face;
            if(f.OriginalArea<=0||changes.Exists(a=>f.Box.Overlaps(a)))continue;
            var e=f.Edges[0];
            previousFaces[(e.Street,e.Start,e.End)]=f;
        }
    }

    // A directed edge has just one face on its left. The first edge
    // locates a candidate, then every junction, street and distance must
    // still match. New edges or edited land go through the full survey.
    Face Unchanged(List<Edge> edges)
    {
        var e=edges[0];
        if(previousFaces==null||!previousFaces.TryGetValue((e.Street,e.Start,e.End),out var f)||f.Edges.Count!=edges.Count)return null;
        for(int i=0;i<edges.Count;i++)
        {
            var old=f.Edges[i];var current=edges[i];
            if(old.Street!=current.Street||old.Start!=current.Start||old.End!=current.End||
                old.From!=current.From||old.To!=current.To)return null;
        }
        return f;
    }

    // PathsNear returns whole spatial buckets, including long routes whose
    // pavement never intersects the face. Only clip the ones that can touch.
    static bool Touches(Street street,FarmBounds box)=>street.LabCorridorBounds.Overlaps(box);
}
