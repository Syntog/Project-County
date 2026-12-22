using System;
using System.Globalization;

namespace ProjectCounty.Foundation
{
    public enum LandConversion { Organic, Unrestricted }

    // The prefix fixes the physical scale and the algorithms for this generation.
    // Keep earlier versions available when adding a new one.
    [Serializable]
    public sealed class WorldRecipe
    {
        public const int CurrentVersion=19;
        public const int MaxCounties=300;
        public const int MinStates=2,MaxStates=4;
        // Keep the native terrain grid pitch. PCW7 starts one level deeper in the quadtree.
        internal int RootLevel=>version>=7?1:0;
        public int ExtentMiles=>1000>>RootLevel;
        public double ExtentMetres=>TerrainMap.Extent/(1<<RootLevel);
        public int version=CurrentVersion,seed=360183,rivers=50,lakes=50,hills=50,ocean=50,counties=8,states=4;
        public string type="CO";
        public LandConversion conversion;
        public bool regionalRoads;
        public bool AutomaticSurvey=>version>=11;

        // Use the full fractional area. Only the numbers displayed in the
        // overview are rounded to whole square miles.
        public static (int states,int counties) CountsForLand(double squareMiles)
        {
            int states=Math.Clamp((int)Math.Ceiling(squareMiles/62500),MinStates,MaxStates);
            int counties=Math.Clamp((int)Math.Round(squareMiles/951,MidpointRounding.AwayFromZero),4,MaxCounties);
            return (states,counties);
        }

        public WorldRecipe Copy()=>(WorldRecipe)MemberwiseClone();
        public bool HasOcean=>type=="CO"||type=="AR"||type=="MX";
        public string TypeName=>type switch
        {
            "CO"=>"Coastal","PL"=>"Plains","MT"=>"Mountains","RH"=>"Rolling Hills",
            "GL"=>"Great Lakes","RV"=>"River Valley","AR"=>"Archipelago","MX"=>"Mixed",_=>null
        };
        public string Code=>FormattableString.Invariant(
            $"PCW{version}-{type}-{seed:D6}-{rivers:D2}-{lakes:D2}-{hills:D2}-{(HasOcean?ocean:50):D2}")+
            (AutomaticSurvey?"":FormattableString.Invariant($"-{counties:D2}")+
                (version>=8?FormattableString.Invariant($"-{states:D2}"):""))+
            (conversion==LandConversion.Unrestricted?"-U":"")+(regionalRoads?"-R":"");
        public bool Valid=>version>=1&&version<=CurrentVersion&&TypeName!=null&&seed>=0&&seed<=999999&&
            InRange(rivers)&&InRange(lakes)&&InRange(hills)&&InRange(ocean)&&
            (HasOcean||ocean==50)&&(AutomaticSurvey||counties>=4&&counties<=(version>=9?MaxCounties:16)&&
            (version<8||states>=MinStates&&states<=MaxStates&&states<=counties))&&
            (conversion==LandConversion.Organic||conversion==LandConversion.Unrestricted)&&(!regionalRoads||version>=6);
        static bool InRange(int n)=>n>=0&&n<=100;
        public static bool TryParse(string text,out WorldRecipe recipe)
        {
            recipe=null;
            if(text==null||text.Length>64)return false;
            string code=text.Trim().ToUpperInvariant();
            bool roads=code.EndsWith("-R",StringComparison.Ordinal);
            string[] parts=(roads?code[..^2]:code).Split('-');
            // Legacy codes retain their exact spelling. The optional suffix is a
            // land-use decision only. It never enters the physical terrain seed.
            int generation=parts[0] switch
            {
                "PCW1"=>1,"PCW2"=>2,"PCW3"=>3,"PCW4"=>4,"PCW5"=>5,
                "PCW6"=>6,"PCW7"=>7,"PCW8"=>8,"PCW9"=>9,"PCW10"=>10,
                "PCW11"=>11,"PCW12"=>12,"PCW13"=>13,"PCW14"=>14,"PCW15"=>15,
                "PCW16"=>16,"PCW17"=>17,"PCW18"=>18,"PCW19"=>19,_=>0
            };
            int fields=generation>=11?7:generation>=8?9:8;
            bool unrestricted=parts.Length==fields+1&&parts[fields]=="U";
            if((parts.Length!=fields&&!unrestricted)||parts[2].Length!=6)return false;
            var r=new WorldRecipe {version=generation,type=parts[1],regionalRoads=roads};
            if(unrestricted)r.conversion=LandConversion.Unrestricted;
            bool Read(int i,out int n)=>int.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out n);
            if(!Read(2,out r.seed)||!Read(3,out r.rivers)||!Read(4,out r.lakes)||!Read(5,out r.hills)||
                !Read(6,out r.ocean)||fields>=8&&!Read(7,out r.counties)||
                fields==9&&(parts[8].Length!=2||!Read(8,out r.states))||!r.Valid)return false;
            recipe=r;
            return true;
        }
    }
}
