using System;
using System.Threading;

namespace ProjectCounty.Foundation
{
    public sealed partial class WorldAtlas
    {
        // The River Valley mask adds a width bias after accumulating flow.
        // A catchment measures contributing cells only.
        internal const int ValleyFlowBonus=65000;
        public enum Destination : byte { Ocean, Lake, MapEdge, ClosedBasin }
        public readonly DrainageMap Drainage;

        public sealed class DrainageMap
        {
            readonly int[] links,flow;
            readonly bool[] trunk;
            readonly byte[] water;
            internal readonly int[] Outlets;

            internal DrainageMap(WorldAtlas atlas,int[] links,int[] flow,CancellationToken token)
            {
                // The flood never mutates these arrays after routing. Hold just
                // the arrays needed for an accepted world across preview changes.
                this.links=links;
                this.flow=flow;
                trunk=atlas.ValleyTrunk;
                water=atlas.Water;
                Outlets=atlas.TraceOutlets(links,token);
            }

            // Follow the priority flood through flats and lakes. Only the
            // world boundary and the seeded deep lake sinks have no successor.
            public int Downstream(int cell)=>-links[cell]-2;
            public int Catchment(int cell)=>flow[cell]-(trunk?[cell]==true?ValleyFlowBonus:0);

            // Each tributary retains its own mouth even when several enter
            // the same lake. Open water is already at its destination.
            public int Outlet(int cell)=>Outlets[cell];
            public Destination EndsAt(int cell)
            {
                int mouth=Outlets[cell];
                if(water[mouth]==Ocean)return Destination.Ocean;
                if(water[mouth]==Lake)return Destination.Lake;
                int next=Downstream(mouth);
                if(next>=0)return water[next]==Ocean?Destination.Ocean:Destination.Lake;
                return mouth<Size||mouth>=Count-Size||(mouth&Mask)==0||(mouth&Mask)==Mask?
                    Destination.MapEdge:Destination.ClosedBasin;
            }
        }

        // Retain the same mouths that define the regional divides. Each link
        // visits a cell removed earlier from the flood, including on flats.
        // Path compression allows every cell to resolve its outlet in O(1).
        int[] TraceOutlets(int[] links,CancellationToken token)
        {
            var outlet=new int[Count];
            Array.Fill(outlet,-1);
            int Down(int i)=>-links[i]-2;
            for(int i=0;i<Count;i++)
            {
                if((i&16383)==0)token.ThrowIfCancellationRequested();
                if(Water[i]==Ocean||Water[i]==Lake){outlet[i]=i;continue;}
                if(outlet[i]>=0)continue;
                int k=i;
                while(outlet[k]<0)
                {
                    int next=Down(k);
                    if(next<0||Water[next]==Ocean||Water[next]==Lake)
                    {
                        outlet[k]=k;
                        break;
                    }
                    k=next;
                }
                for(int j=i;outlet[j]<0;j=Down(j))outlet[j]=outlet[k];
            }
            return outlet;
        }
    }
}
