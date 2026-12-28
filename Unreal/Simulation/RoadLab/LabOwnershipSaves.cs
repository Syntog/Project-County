using System;
using System.Linq;
using System.IO;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

// A surveyed tile is saved as a whole. An unopened tile needs only the seed
// and the common clock to reproduce the same claims and family succession.
[Serializable] public sealed class OwnershipRecord
{
    public int turn;
    public double elapsed;
    public TownSimulation.Holding[] titles;
}

public sealed partial class TownSimulation
{
    internal OwnershipRecord ExportOwnership()
    {
        if(countyTurn==0&&deeds.Count==0&&currentTime<=tenureClock)return null;
        return new OwnershipRecord
        {
            turn=countyTurn,elapsed=Math.Max(0,currentTime-tenureClock),
            titles=deeds.Values.OrderBy(h=>h.Id).Select(ExportTitle).ToArray()
        };
    }

    static Holding ExportTitle(Holding h)
    {
        var copy=h.Copy();
        copy.boundary=Land.Rings(h.Shape);
        // Empty is a completed sale. Null means the original holding is
        // intact. Preserve winding for islands and holes left by roads.
        copy.remaining=h.Available==h.Shape?null:Land.Rings(h.Available);
        return copy;
    }

    static Holding ReadTitle(Holding saved)
    {
        var h=saved.Copy();
        h.Shape=Land.OrientedPaths(h.boundary);
        h.Available=h.remaining==null?h.Shape:Land.OrientedPaths(h.remaining);
        h.boundary=h.remaining=null;
        h.Box=Land.Bounds(h.Shape);h.Access=-1;
        return h;
    }

    internal static bool ValidOwnership(OwnershipRecord record,double extent,bool delta=false)
    {
        if(record==null)return true;
        if(record.turn<0||record.turn>int.MaxValue-2000||record.titles==null||
            !double.IsFinite(record.elapsed)||record.elapsed<0||record.elapsed>TimeSpan.MaxValue.TotalSeconds)return false;
        int previous=0,originStart=0;
        foreach(var h in record.titles)
        {
            if(h==null||h.Id<=previous||h.Origin>h.Id||h.Origin<=0||h.Holder<1||h.Family<1||
                h.Since< -2000||h.Since>Math.Max(10000,record.turn)||h.Generation<0||h.Joint is <1 or >4||
                h.Personality<0||h.Personality>=OwnerKinds.Length||h.Trades<0||
                string.IsNullOrEmpty(h.Use)||h.Use.Length>64||h.Response?.Length>96||
                h.NextTransfer<0||!double.IsFinite(h.Attachment+h.Money+h.Privacy+h.Interest+
                h.Cooperation+h.Retain+h.Acres+h.Taken+h.Compensation)||h.Taken<0||h.Compensation<0||
                h.Acres<=0||h.boundary is not {Length:>0})return false;
            var (x,z)=TileOf(h.Id);
            bool first=previous==0||TileOf(previous)!=(x,z);
            if(first)originStart=TitleId(x,z,0);
            if(!delta&&h.Id!=(first?originStart:previous+1)||
                h.Origin<originStart||h.Id-originStart>=1024)return false;
            var bounds=new FarmBounds((x-.65)*TileSpan,(z-.65)*TileSpan,(x+.65)*TileSpan,(z+.65)*TileSpan);
            if(!Valid(h.boundary)||h.remaining!=null&&!Valid(h.remaining))return false;
            previous=h.Id;

            bool Valid(FarmRing[] rings)
            {
                foreach(var ring in rings)
                {
                    if(ring?.points is not {Length:>=3})return false;
                    foreach(var point in ring.points)
                        if(!ValidPoint(point.Point,extent)||!bounds.Contains(point.Point))return false;
                }
                return true;
            }
        }
        return true;
    }

    internal void RestoreOwnership(OwnershipRecord record)
    {
        if(!ValidOwnership(record,map.ExtentMetres))throw new InvalidDataException("Invalid regional land titles.");
        registry.Clear();previewTitles.Clear();deeds.Clear();
        actions.Clear();history.Clear();accessRevision=-1;
        dirtyTitles.Clear();OwnershipRevision++;
        countyTurn=record?.turn??0;
        tenureClock=currentTime-(record?.elapsed??0);
        if(record==null)return;
        foreach(var saved in record.titles)
        {
            var h=ReadTitle(saved);
            var key=TileOf(h.Id);
            if(!registry.Tiles.TryGetValue(key,out var tile))registry.Tiles[key]=tile=new();
            tile.Add(h);
            deeds.Add(h.Id,h);
            if(!h.Released&&h.NextTransfer>countyTurn)
                registry.Transfers.Enqueue((h,tile),(h.NextTransfer,h.Id));
        }
    }
}
