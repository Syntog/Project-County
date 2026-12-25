#pragma once

#include "CoreMinimal.h"

class ALandscapeStreamingProxy;

namespace CountyNativeHeights
{
    // Heights are the 505 x 505 north-first samples in Landscape uint16 units.
    // Set the proxy transform first, so the normals use the live sample spacing.
    bool Update(ALandscapeStreamingProxy* Proxy, TArrayView<const uint16> Heights);
}
