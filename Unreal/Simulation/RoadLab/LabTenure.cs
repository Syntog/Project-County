using System;
using System.Linq;
using System.Collections.Generic;
using Clipper2Lib;
using RoadLab;
using Lab=RoadLab.Tuning;
using Land=ProjectCounty.Foundation.FarmPlotGeometry;

namespace ProjectCounty.Foundation;

public sealed partial class TownSimulation
{
    // Every town uses the same cadastral grid. Even the 1,000-mile legacy
    // map fits in a 512 x 512 grid, with space for 1,024 titles per tile.
    // A 3,200 m tile including jitter can contain at most 843 five-acre lots.
    const double TileSpan=3200;
    sealed class LandRegister
    {
        internal readonly Dictionary<(int,int),List<Holding>> Tiles=new();
        internal readonly PriorityQueue<(Holding parcel,List<Holding> tile),(int year,int id)> Transfers=new();

        internal void Clear(){Tiles.Clear();Transfers.Clear();}
    }
    readonly LandRegister registry=new(),previewTitles=new();
    readonly Dictionary<int,Holding> deeds=new();
    internal readonly List<Transfer> history=new();
    bool Established=>Lab.I("startMode")==1;

    // The road grid moves with each town. Title corners, ownership dates,
    // and inheritances instead use only the region seed and fixed coordinates.
    double TitleNoise(int x,int z,int salt)
    {
        uint h=unchecked((uint)RoadSeed^((uint)x*0x9e3779b9u)^((uint)z*0x85ebca6bu)^((uint)salt*0xc2b2ae35u));
        h=unchecked((h^(h>>16))*0x7feb352du);
        h=unchecked((h^(h>>15))*0x846ca68bu);
        return (h^(h>>16))/4294967296d;
    }

    static int TitleId(int i,int j,int index)=>((j*512+i)<<13)+index+1;
    static (int i,int j) TileOf(int id)=>((id>>13)&511,id>>22);
    static int Heir(Holding h)=>h.Id+((h.Generation&7)<<10);

    static (Paths64 a,Paths64 b) DivideParcel(Paths64 shape,double bias,double angle)
    {
        var box=Land.Bounds(shape);
        var c=box.Center;
        double ux=Math.Cos(angle),uz=Math.Sin(angle);
        if(box.Width<box.Height)(ux,uz)=(-uz,ux);
        var extent=box.Width+box.Height+5;
        var pivot=bias*Math.Max(box.Width,box.Height);
        FarmVertex P(double x,double z)=>new(c.X+ux*x-uz*z,c.Z+uz*x+ux*z);
        var half=new Paths64{Land.Path(new[]{P(-extent,-extent),P(pivot,-extent),P(pivot,extent),P(-extent,extent)})};
        return (Clipper.Intersect(shape,half,FillRule.NonZero),Clipper.Difference(shape,half,FillRule.NonZero));
    }

    List<Holding> SurveyTile(int i,int j,bool preview)
    {
        if(registry.Tiles.TryGetValue((i,j),out var existing))return existing;
        var register=preview?previewTitles:registry;
        if(preview&&register.Tiles.TryGetValue((i,j),out existing))return existing;
        if(preview&&register.Tiles.Count>=256)register.Clear();
        var tile=register.Tiles[(i,j)]=new();
        FarmVertex Corner(int x,int z)=>new(TileSpan*(x-.5+.29*(TitleNoise(x,z,720)-.5)),
            TileSpan*(z-.5+.29*(TitleNoise(x,z,721)-.5)));
        var all=new Paths64{Land.Path(new[]{Corner(i,j),Corner(i+1,j),Corner(i+1,j+1),Corner(i,j+1)})};
        var extent=map.ExtentMetres;
        var tileBox=Land.Bounds(all);
        if(tileBox.Left<0||tileBox.Bottom<0||tileBox.Right>extent||tileBox.Top>extent)
            all=Clipper.Intersect(all,Land.Box(new(0,0,extent,extent)),FillRule.NonZero);
        if(all.Count==0)return tile;
        // An employer can open or close after a player visits a tile. Keep
        // the original subdivision tied to the immutable settlement survey.
        var vicinity=tileBox.Expanded(8500);
        var sites=map.BaseJurisdictions.Areas.Where(a=>a.IsCity&&vicinity.Contains(a.Label))
            .Select(a=>a.Label).ToArray();
        double total=OwnerWeights.Sum(id=>Lab.D(id));
        double regional=TitleNoise(i,j,725);
        void Partition(Paths64 land,int key,int depth,Holding neighbor=null)
        {
            var box=Land.Bounds(land);
            double Draw(int salt)=>TitleNoise(i,j,810+key*37+salt);
            double ac=Land.Acres(land);
            double distance=8500;
            foreach(var site in sites)distance=Math.Min(distance,SpanLength(site,box.Center));
            double remote=Math.Clamp(distance/8500,0,1);
            double chance=Lab.Fraction("farmScale")*(.38+.64*remote+.58*regional);
            if(depth<10&&ac>13&&(ac>2000||Draw(12)>chance*Math.Pow(Math.Min(1,110/ac),.49))&&
                (ac>70||Draw(13)<ac/74))
            {
                var (a,b)=DivideParcel(land,.38*(Draw(14)-.5),.9*(Draw(15)-.5));
                if(Math.Min(Land.Acres(a),Land.Acres(b))>=5)
                {
                    Partition(a,2*key,depth+1);
                    Partition(b,2*key+1,depth+1,Draw(16)<.24?tile[^1]:null);
                    return;
                }
            }
            double choice=Draw(0)*total;
            int type=total==0?2:0;
            while(type<4&&choice>=Lab.D(OwnerWeights[type]))choice-=Lab.D(OwnerWeights[type++]);
            if(neighbor!=null)type=neighbor.Personality;
            double initial=Lab.Fraction("initialClaims");
            double draw=Draw(1),later=(draw-initial)/Math.Max(.00001,1-initial);
            int id=TitleId(i,j,tile.Count);
            int holder=neighbor?.Holder??id;
            var p=new Holding{Id=id,Origin=id,Holder=holder,Family=holder,Shape=land,Available=land,Box=box,Acres=ac,
                Use=type==3?"Investment land":Uses[(int)(Draw(2)*Uses.Length)],Personality=type,
                Attachment=new[]{1.2,.85,.59,.77,.23}[type]+(Draw(3)-.5)*.24,
                Money=(type is 3 or 4?.7:.12)+Draw(4)*.3,Privacy=Draw(5),
                Interest=(type==4?.7:.09)+Draw(6)*.3,Cooperation=Draw(7),
                Retain=Math.Max(Lab.D("ruralMin"),Lab.D("keepAcres")*(1+Draw(5)*1.2))};
            double delay=.63+.27*remote+.08*Math.Abs(map.NaturalHeight(box.Center.X,box.Center.Z)-100)/14+
                .06*regional+(p.Use=="Woodland"?.07:0);
            p.Since=draw<initial?(Established?-(int)(Draw(9)*Lab.I("historyYears")*10):0):
                Math.Clamp((int)Math.Ceiling(later*delay*Lab.I("claimYears")),1,Lab.I("claimYears"));
            p.Inherited=p.Since;
            if(!preview){deeds.Add(id,p);MarkTitle(p);}
            tile.Add(p);
            Schedule(register,p,tile,p.Since);
        }
        Partition(all,1,0);
        Inherit(register);
        return tile;
    }

    // Opening the ownership overlay must not change the save, turn order or
    // prices. Read-only previews catch up to the same clock in a bounded cache.
    internal IEnumerable<Holding> VisibleHoldings(FarmBounds box)=>
        InBox(box,preview:true);

    IEnumerable<Holding> InBox(FarmBounds box,bool registeredOnly=false,bool preview=false)
    {
        if(preview)Inherit(previewTitles);
        static int Low(double a)=>Math.Max(0,(int)Math.Ceiling(a/TileSpan-.65));
        int High(double a)=>(int)Math.Floor(Math.Min(a,map.ExtentMetres)/TileSpan+.65);
        for(int x=Low(box.Left);x<=High(box.Right);x++)
        for(int z=Low(box.Bottom);z<=High(box.Top);z++)
        {
            if(registeredOnly&&!registry.Tiles.ContainsKey((x,z)))continue;
            foreach(var h in SurveyTile(x,z,preview))
                if(h.Box.Overlaps(box))yield return h;
        }
    }
    IEnumerable<Holding> Holdings(PlanSite site)=>InBox(Land.Bounds(new Paths64{
        Land.Path(FlowLand(site).Sides.Select(e=>new FarmVertex(e.B)))}));

    internal void SurveyCounty()
    {
        if(countyTown==null)return;
        var c=countyTown.Center;
        foreach(var h in InBox(new(c.X,c.Z,c.X,c.Z))){}
    }

    void Schedule(LandRegister register,Holding h,List<Holding> tile,int start)
    {
        var c=h.Box.Center;
        int duration=(int)(Lab.I("generation")*10*(.68+.64*TitleNoise((int)c.X,(int)c.Z,576+h.Generation)));
        h.NextTransfer=start+duration;
        register.Transfers.Enqueue((h,tile),(h.NextTransfer,h.Id));
    }

    internal void AdvanceTenure(int elapsedReviews=1)
    {
        if(elapsedReviews<=0)return;
        countyTurn+=elapsedReviews;
        Inherit(registry);
    }
    void Inherit(LandRegister register)
    {
        var succession=register.Transfers;
        while(succession.TryPeek(out var item,out var due)&&due.year<=countyTurn)
        {
            succession.Dequeue();
            var (h,tile)=item;
            if(h.Released||Land.Acres(h.Available)<.1)continue;
            int previous=h.Holder;
            var c=h.Box.Center;
            double Roll(int salt)=>TitleNoise((int)c.X,(int)c.Z,due.year*11+salt);
            h.Generation++;h.Holder=Heir(h);h.Inherited=due.year;
            h.Joint=1;
            string status="Family buyout";
            // Only divide transferable land. Sold titles and reserved rights
            // have already been subtracted and can never re-enter a sale.
            if(Land.Acres(h.Available)>24&&Roll(1)<Lab.Fraction("divideLand"))
            {
                var (keep,part)=DivideParcel(h.Available,.27*(Roll(4)-.5),.55*(Roll(5)-.5));
                if(Land.Acres(part)>=5&&Land.Acres(keep)>=5&&part.Count==1&&keep.Count==1)
                {
                    var (i,j)=TileOf(h.Id);
                    var heir=new Holding{Id=TitleId(i,j,tile.Count),Origin=h.Origin,Family=h.Family,Generation=h.Generation,
                        Since=h.Since,Inherited=due.year,Use=h.Use,Shape=part,Available=part,Box=Land.Bounds(part),Acres=Land.Acres(part),
                        Personality=h.Personality,Attachment=h.Attachment,Privacy=h.Privacy,Money=h.Money,Cooperation=h.Cooperation,
                        Interest=h.Interest,Retain=h.Retain};
                    h.Available=keep;
                    heir.Holder=Heir(heir);
                    if(register==registry)
                    {
                        deeds.Add(heir.Id,heir);
                        MarkTitle(heir);
                        history.Add(new(due.year,heir.Id,h.Family,previous,heir.Holder,"Inherited parcel",heir.Acres));
                    }
                    tile.Add(heir);
                    Schedule(register,heir,tile,due.year);
                    status="Divided inheritance";
                }
            }
            if(status=="Family buyout")
            {
                if(Roll(2)<.35){status="Joint inheritance";h.Joint=2+(int)(Roll(3)*3);}
                else if(Roll(2)>.82){status="Estate sale";h.Family=h.Holder;h.Personality=3;h.Money=.85;}
            }
            h.Attachment=Math.Clamp(h.Attachment+(h.Joint>1?.06:-.05)+.2*(Roll(6)-.5),.18,1.2);
            if(register==registry)
            {
                MarkTitle(h);
                if(history.Count>=8192)history.RemoveRange(0,4096);
                history.Add(new(due.year,h.Id,h.Family,previous,h.Holder,status,Land.Acres(h.Available)));
            }
            Schedule(register,h,tile,due.year);
        }
    }
}
