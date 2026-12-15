using System;
using System.Collections.Generic;

namespace AtmosTemps;

// Isolate the catalog from the Windows adapter probe for deterministic tests.
internal static class WindowsGpu
{
    internal static List<RenderAdapter> RenderAdapters()=>throw new InvalidOperationException();
}

public static class RenderChoicesTest
{
    private static void Check(bool ok,string description)
    {
        if(!ok)throw new InvalidOperationException(description);
    }

    public static void Run()
    {
        var cpu=new RenderChoices(Array.Empty<RenderAdapter>());
        Check(cpu.Options.Count==1 && cpu.Default.Code==0 && cpu.Map=="" &&
            cpu.Resolve(2).Code==0 && cpu.Resolve("cpu").Code==0,"CPU-only system");

        var amd=new RenderAdapter(14,"Radeon",0x1002,"gpu1","05:00.0",0x11);
        var single=new RenderChoices(new[]{amd});
        Check(single.Default.Label=="Radeon" && single.Map=="17:0000000000000011" &&
            single.Resolve(0).Code==0 && single.Resolve(1).Code==17,"AMD and legacy preferences");

        var other=amd with {Slot=0,Address="06:00.0",Luid=0x12};
        var intel=new RenderAdapter(2,"Intel",0x8086,"gpu2",null,0x13);
        var nv=new RenderAdapter(1,"NVIDIA",0x10de,"gpu3","02:00.0",0x14);
        var cards=new RenderChoices(new[]{other,nv,intel,amd,amd with {Slot=6}});
        Check(cards.Default.Label=="Intel" && cards.Options.Count==5 &&
            cards.Resolve(1).Code==5 && cards.Resolve(2).Code==4 && cards.Resolve("cpu").Code==0,
            "Default, legacy, and duplicate adapters");
        Check(cards.Options[2].Label!=cards.Options[3].Label &&
            cards.Resolve(single.Default.Preference).Code==17,"Same-model GPUs");

        var reordered=new RenderChoices(new[]{other with {Slot=14},amd with {Slot=0,Luid=0x42}});
        Check(reordered.Resolve(single.Default.Preference).Code==3 &&
            reordered.Resolve(cards.Options[3].Preference).Code==17,"Keep PCI selection across reorder");
        Check(cards.Resolve("gpu:removed")==cards.Default && cards.Resolve(17)==cards.Default,
            "Stale or reassigned slot");
        Check(RenderChoices.IsRenderer(0x232B) && RenderChoices.IsRenderer(0x2313) &&
            !RenderChoices.IsRenderer(0x342) && !RenderChoices.IsRenderer(0x41) &&
            !RenderChoices.IsRenderer(5) && !RenderChoices.IsRenderer(2),"Display-only and software devices");
    }
}
