using System;
using System.Collections.Generic;
using ProjectCounty.Foundation;
using UnityEditor;
using Debug=UnityEngine.Debug;
using Area=ProjectCounty.Foundation.JurisdictionMap.Area;

public static class CityBoundaryCheck
{
    // Camera centers from the eight December 20 reports, in capture order.
    // Resolve against the original survey, then follow each site by its stable ID.
    static readonly MapPoint[] Views={
        new(294007.82,333169.85),new(232510.49,355707.29),
        new(170350.82,341258.70),new(136663.50,352663.90),
        new(162936.51,467397.62),new(150535.45,481736.88),
        new(131133.80,503445.91),new(685659.81,523661.74)
    };

    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("City limits: "+message);
    }

    [MenuItem("Project County/Verify City Boundary Shapes")]
    public static void Verify()
    {
        GeneratedWorld Survey(int version)
        {
            string code=$"PCW{version}-MT-522876-50-50-50-50-R";
            Require(WorldRecipe.TryParse(code,out var recipe)&&recipe.Code==code,"invalid code "+code);
            return GeneratedWorld.Generate(recipe);
        }
        var prior=Survey(12);
        var current=Survey(13);
        Require(prior.Counties.Areas.Count==current.Counties.Areas.Count,"the survey changed size");
        foreach(var a in prior.Counties.Areas)
        {
            var b=current.Counties.Find(a.Id);
            Require(b!=null&&a.IsCity==b.IsCity&&a.Label.Equals(b.Label)&&a.Name==b.Name&&
                a.IsCountySeat==b.IsCountySeat&&a.CountyId==b.CountyId&&a.SettlementType==b.SettlementType,
                "identity, role or position changed at "+a.Name);
            if(!a.IsCity)continue;
            Require(current.Counties.CountyAt(b.Label)?.Id==a.CountyId,"surrounding county changed at "+a.Name);
            CheckEdges(current,b);
        }

        var seen=new HashSet<string>();
        double oldNotch=0,newNotch=0,oldWaist=0,newWaist=0,oldRipple=0,newRipple=0;
        int improved=0;
        foreach(var view in Views)
        {
            var site=prior.Counties.CityAt(view);
            Require(site!=null&&seen.Add(site.Id),"missing or repeated capture near "+view.X);
            var a=Measure(site);
            var b=Measure(current.Counties.Find(site.Id));
            Debug.Log($"City {seen.Count} {site.Name}: notch {a.notch:F3} -> {b.notch:F3}, "+
                $"waist {a.waist:F3} -> {b.waist:F3}, scalloping {a.ripple:F4} -> {b.ripple:F4}");
            oldNotch+=a.notch;newNotch+=b.notch;
            oldWaist+=a.waist;newWaist+=b.waist;
            oldRipple+=a.ripple;newRipple+=b.ripple;
            if(b.notch<a.notch&&b.ripple<a.ripple)improved++;
        }
        // A real tributary enters the sixth site. Allow a bank to retain an
        // indentation while requiring broad improvement across the captures.
        Require(improved>=6&&newNotch<oldNotch*.75&&newWaist<oldWaist*.65&&newRipple<oldRipple*.70,
            "insufficient improvement in the eight captured city outlines");
        SettlementAccessCheck.VerifyLimits(current);
        Debug.Log("City limits passed the eight captures, site continuity and overlap checks.");
    }

    static void CheckEdges(GeneratedWorld world,Area site)
    {
        // Test between vertices too. An inward bend can fit inside one
        // chord even if both ends lie entirely on dry ground.
        var ring=site.Perimeter;
        bool frontage=false;
        for(int i=1;i<ring.Count;i++)
        {
            var a=ring[i-1];var b=ring[i];
            double x=b.X-a.X,z=b.Z-a.Z;
            double length=Math.Sqrt(x*x+z*z);
            if(length>=36.02)frontage=true; // 36 m after rounding to centimetres.
            for(double d=0;d<length;d+=4)
                if(world.Shores.Signed(a.X+x*d/length,a.Z+z*d/length)>=0)
                    throw new InvalidOperationException("City limits crossed water at "+site.Name);
        }
        Require(frontage,"no street frontage for annexation at "+site.Name);
    }

    static (double notch,double waist,double ripple) Measure(Area site)
    {
        // Equal arc lengths make the test independent of the generator's
        // vertex count and of how many points remain on straight boundaries.
        const int n=128;
        var ring=site.Perimeter;
        var lengths=new double[ring.Count];
        double winding=0;
        for(int i=1;i<ring.Count;i++)
        {
            var a=ring[i-1];var b=ring[i];
            double x=b.X-a.X,z=b.Z-a.Z;
            lengths[i]=lengths[i-1]+Math.Sqrt(x*x+z*z);
            winding+=(a.X-site.Label.X)*z-(a.Z-site.Label.Z)*x;
        }
        double radius=Math.Sqrt(Math.Abs(winding)/(2*Math.PI));
        var points=new MapPoint[n];
        int edge=1;
        for(int i=0;i<n;i++)
        {
            double d=i*lengths[^1]/n;
            while(lengths[edge]<=d)edge++;
            double t=(d-lengths[edge-1])/(lengths[edge]-lengths[edge-1]);
            var a=ring[edge-1];var b=ring[edge];
            points[i]=new MapPoint(a.X+t*(b.X-a.X),a.Z+t*(b.Z-a.Z));
        }

        // Inward deviation from the chord, in units of the equal-area circle
        // radius. Convex corners and straight streets contribute zero.
        double Depth(int i,int span)
        {
            var a=points[(i+n-span)%n];var b=points[(i+span)%n];var p=points[i];
            double x=b.X-a.X,z=b.Z-a.Z;
            return Math.Max(0,Math.Sign(winding)*(x*(p.Z-a.Z)-z*(p.X-a.X))/(radius*Math.Sqrt(x*x+z*z)));
        }
        double notch=0,waist=0,ripple=0;
        var broad=new double[n];
        for(int i=0;i<n;i++)
        {
            notch=Math.Max(notch,Depth(i,6));
            ripple+=Depth(i,3)/n;
            broad[i]=Depth(i,13);
        }
        // A pinch requires wide indentations on both sides of the site.
        for(int i=0;i<n;i++)
        for(int j=3*n/8;j<=5*n/8;j++)
            waist=Math.Max(waist,Math.Min(broad[i],broad[(i+j)%n]));
        return (notch,waist,ripple);
    }
}
