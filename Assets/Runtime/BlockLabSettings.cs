using System;

namespace ProjectCounty.Foundation
{
    [Serializable]
    internal sealed class BlockLabSettings
    {
        public int seed=1;
        public bool autoAcres=true;
        public float acres=2,variation=.25f,aspect=1.55f,setback=40,setbackVariation=.55f,rearChance=.2f;
        public int[] excludedRoads=Array.Empty<int>();

        // All values except the list of road IDs are portable between blocks.
        internal BlockLabSettings Copy()
        {
            var copy=(BlockLabSettings)MemberwiseClone();
            copy.excludedRoads=(int[])excludedRoads.Clone();
            return copy;
        }
    }

    [Serializable]
    internal sealed class BlockLabDiagnostics
    {
        public int attempts,failedFit,failedAccess,failedSite,failedSize;
        public string message;
    }
}
