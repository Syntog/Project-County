#pragma once

#include "CoreMinimal.h"

class FJsonObject;
class UWorld;

void RunCountyRoadBLDTest(UWorld* World,TSharedRef<FJsonObject> Checks,TSharedRef<FJsonObject> Observations);
void CollectCountyRoadBLDResults(UWorld* World,TSharedRef<FJsonObject> Observations);
