#pragma once

#include "CoreMinimal.h"

class FJsonObject;
class UWorld;

void RunCountyKitTests(UWorld* World, TSharedRef<FJsonObject> Checks, TSharedRef<FJsonObject> Observations);
void CollectCountyKitResults(UWorld* World, TSharedRef<FJsonObject> Checks, TSharedRef<FJsonObject> Observations);
