#pragma once

#include "CoreMinimal.h"

class ALandscapeStreamingProxy;

namespace CountyNativeCollision
{
    // Call on the game thread after assigning the proxy transform. Heights
    // are the same north-first, unsigned 16-bit samples uploaded for rendering.
    bool Update(ALandscapeStreamingProxy* Proxy,TArrayView<const uint16> Heights);
}
