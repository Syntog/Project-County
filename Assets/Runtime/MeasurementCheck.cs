#if UNITY_EDITOR
using System;

namespace ProjectCounty.Foundation
{
    public static class MeasurementCheck
    {
        public static void Verify()
        {
            var origin=new MapPoint(0,0);
            var zero=new MapMeasurements(origin,origin);
            Near(zero.Feet,0);Near(zero.Acres,0);Near(zero.PerimeterFeet,0);
            Near(zero.Bearing,0);
            if(zero.Direction.Length!=0)throw new InvalidOperationException("A zero-length line has no compass direction.");

            var east=new MapMeasurements(origin,new MapPoint(1609.344,0));
            Near(east.Miles,1);Near(east.Feet,5280);Near(east.SquareFeet,0);
            Compass(east,90,"E");
            var mileSquare=new MapMeasurements(origin,new MapPoint(1609.344,1609.344));
            Near(mileSquare.SquareMiles,1);Near(mileSquare.Acres,640);Near(mileSquare.Miles,Math.Sqrt(2));
            Compass(mileSquare,45,"NE");

            // One furlong by one chain is an acre. Use large positions to
            // catch measurements made after conversion to float world space.
            var start=new MapPoint(1500000,1300000);
            foreach(int x in new[]{-1,1})
            foreach(int z in new[]{-1,1})
            {
                var end=new MapPoint(start.X+x*201.168,start.Z+z*20.1168);
                var lot=new MapMeasurements(start,end);
                Near(lot.WidthFeet,660);Near(lot.HeightFeet,66);
                Near(lot.PerimeterFeet,1452);Near(lot.SquareFeet,43560);Near(lot.Acres,1);
                var reversed=new MapMeasurements(end,start);
                Near(reversed.Acres,lot.Acres);Near(reversed.Feet,lot.Feet);
                Near(reversed.Bearing,(lot.Bearing+180)%360);
            }

            Compass(new MapMeasurements(start,new MapPoint(start.X,start.Z+1)),0,"N");
            Compass(new MapMeasurements(start,new MapPoint(start.X,start.Z-1)),180,"S");
            Compass(new MapMeasurements(start,new MapPoint(start.X-1,start.Z)),270,"W");
            Compass(new MapMeasurements(start,new MapPoint(start.X-1,start.Z+100)),359.4270613023165,"N");
            Near(new MapMeasurements(start,new MapPoint(start.X-.9144,start.Z+1.2192)).Feet,5);
            Near(new MapMeasurements(origin,new MapPoint(TerrainMap.Extent,TerrainMap.Extent)).SquareMiles,1000000);
            UnityEngine.Debug.Log("Map measurements passed. Miles, feet, acres, reverse drags and bearings at map scale verified.");
        }

        static void Compass(MapMeasurements value,double degrees,string direction)
        {
            Near(value.Bearing,degrees);
            if(value.Direction!=direction)
                throw new InvalidOperationException($"Expected {direction}, received {value.Direction}.");
        }

        static void Near(double actual,double expected)
        {
            if(!double.IsFinite(actual)||Math.Abs(actual-expected)>1e-8*Math.Max(1,Math.Abs(expected)))
                throw new InvalidOperationException($"Expected {expected}, received {actual}.");
        }
    }
}
#endif
