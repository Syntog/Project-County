using ProjectCounty.Foundation;

// Build an offline landscape input with the same controller and exporter as
// the Windows player. The reference, when supplied, is read only after export.
bool test=args.SequenceEqual(["--test-partition"]);
if(args.Length!=0 && !(args.Length==2 && args[0]=="--compare") && !args.SequenceEqual(["--verify"]) && !test)
{
    Console.Error.WriteLine("Usage: CountyNativeLandscape [--compare <packaged export folder> | --verify | --test-partition]");
    return 2;
}
try
{
    if(test)
    {
        var profile=Directory.CreateTempSubdirectory("CountyPartition-");
        try { PartitionChecks.Run(profile.FullName); }
        finally { profile.Delete(true); }
        return 0;
    }
    string root=Path.Combine(FindProjectRoot(),"Local","NativeLandscape");
    string target=Path.Combine(root,"County_"+AlpineChecks.HeightDigest[..32].ToLowerInvariant());
    if(args.Length>0 && args[0]=="--verify")
    {
        AlpineChecks.Validate(target);
        Console.WriteLine($"Verified {target}");
        return 0;
    }

    Directory.CreateDirectory(root);
    var scratch=Directory.CreateDirectory(Path.Combine(root,"Generating_"+Guid.NewGuid().ToString("N")));
    try
    {
        UnityEngine.Application.UseLoopbackProfile(Path.Combine(scratch.FullName,"Profile"));
        using var player=new CountyController();
        Snapshot Send(Order order)
        {
            order.saveRoot=scratch.FullName;
            var frame=player.Handle(order);
            if(!frame.ok||frame.seed!=AlpineChecks.Seed||frame.seconds!=0||frame.network!="")
                throw new InvalidOperationException("Alpine Pass generation failed. "+frame.status);
            return frame;
        }
        Console.WriteLine("Generating Alpine Pass from "+AlpineChecks.Seed);
        Send(new Order{action="new",kind="MT",seed=AlpineChecks.Seed,grid=33,span=AlpineChecks.Width});
        var view=Send(new Order{action="view",cx=AlpineChecks.East,cy=AlpineChecks.North,
            span=AlpineChecks.Width,grid=AlpineChecks.Side});
        Send(new Order{action="heightmap",grid=33});
        var generated=Directory.GetDirectories(Path.Combine(scratch.FullName,"Landscapes"),"County_*").Single();
        AlpineChecks.Validate(generated,view);
        if(args.Length==2)AlpineChecks.Compare(generated,Path.GetFullPath(args[1]));

        // A deterministic name lets the cook find exactly one approved source.
        // Refuse unexpected changes rather than replacing another build's files.
        if(Directory.Exists(target))AlpineChecks.Compare(generated,target);
        else Directory.Move(generated,target);
        Console.WriteLine($"Ready {target}");
        return 0;
    }
    finally
    {
        scratch.Delete(true);
    }
}
catch(Exception e)
{
    Console.Error.WriteLine("Landscape generation failed. "+e.GetBaseException().Message);
    return 1;
}

static string FindProjectRoot()
{
    foreach(string start in new[]{AppContext.BaseDirectory,Directory.GetCurrentDirectory()})
    for(var dir=new DirectoryInfo(start);dir!=null;dir=dir.Parent)
    {
        foreach(string candidate in new[]{dir.FullName,Path.Combine(dir.FullName,"Unreal")})
            if(File.Exists(Path.Combine(candidate,"ProjectCounty.uproject")))return candidate;
    }
    throw new DirectoryNotFoundException("Run in the Project County repository.");
}
