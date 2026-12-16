using System;

namespace ProjectCounty.Foundation
{
    // Plan distances and areas use map coordinates, independent of the camera,
    // terrain relief and the current floating origin. North is positive Z.
    internal readonly struct MapMeasurements
    {
        const double MetresPerFoot=.3048, FeetPerMile=5280, SquareFeetPerAcre=43560;
        static readonly string[] Directions={
            "N","NNE","NE","ENE","E","ESE","SE","SSE",
            "S","SSW","SW","WSW","W","WNW","NW","NNW"
        };

        public double Feet {get;}
        public double Miles=>Feet/FeetPerMile;
        public double WidthFeet {get;}
        public double HeightFeet {get;}
        public double PerimeterFeet=>2*(WidthFeet+HeightFeet);
        public double SquareFeet=>WidthFeet*HeightFeet;
        public double Acres=>SquareFeet/SquareFeetPerAcre;
        public double SquareMiles=>SquareFeet/(FeetPerMile*FeetPerMile);
        public double Bearing {get;}
        public string Direction=>Feet==0?string.Empty:Directions[(int)(Bearing/22.5+.5)%Directions.Length];

        public MapMeasurements(MapPoint a,MapPoint b)
        {
            double east=b.X-a.X,north=b.Z-a.Z;
            WidthFeet=Math.Abs(east)/MetresPerFoot;
            HeightFeet=Math.Abs(north)/MetresPerFoot;
            Feet=Math.Sqrt(east*east+north*north)/MetresPerFoot;
            // Clockwise from north, preserving the direction of the drag.
            double degrees=Math.Atan2(east,north)*(180/Math.PI);
            Bearing=Feet==0?0:(degrees+360)%360;
        }
    }
}
