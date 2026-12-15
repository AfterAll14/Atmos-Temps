using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AtmosTemps;

internal sealed record RenderAdapter(int Slot,string Name,uint Vendor,string Model,string Address,ulong Luid);
internal sealed record RenderChoice(int Code,string Label,string Preference,uint Vendor);

// DXGI adapter slots can move. Keep PCI identity across launches and pass the
// current Windows LUID to the renderer so it selects the exact card this session.
internal sealed class RenderChoices
{
    private static readonly Lazy<RenderChoices> saved=new(()=>new RenderChoices(WindowsGpu.RenderAdapters()));
    internal static RenderChoices Current => saved.Value;
    internal readonly List<RenderChoice> Options=new();
    internal string Map { get; }
    internal RenderChoice Default => Options[0];

    internal static bool IsRenderer(uint type)
    {
        const uint render=1,software=4,indirectDisplay=64;
        return (type&(render|software|indirectDisplay))==render;
    }

    internal RenderChoices(IEnumerable<RenderAdapter> detected)
    {
        var cards=detected.Where(a=>a.Slot is >=0 and <=251 && a.Luid!=0)
            .DistinctBy(a=>a.Luid).OrderBy(a=>a.Vendor switch { 0x8086=>0,0x10de=>1,_=>2 })
            .ThenBy(a=>a.Address==null).ThenBy(a=>a.Address,StringComparer.Ordinal).ThenBy(a=>a.Slot).ToList();
        var map=new List<string>();
        foreach(var a in cards)
        {
            // Codes 1 and 2 remain reserved for older vendor-based clients.
            int code=3+a.Slot;
            string label=a.Name, location=a.Address;
            if(location==null || cards.Count(b=>b.Model==a.Model && b.Address==location)>1)
                location="slot-"+a.Slot.ToString(CultureInfo.InvariantCulture);
            if(cards.Count(b=>String.Equals(b.Name,a.Name,StringComparison.OrdinalIgnoreCase))>1)
                label+=" ("+location+")";
            Options.Add(new RenderChoice(code,label,"gpu:"+a.Model+"@"+location,a.Vendor));
            map.Add(code.ToString(CultureInfo.InvariantCulture)+":"+a.Luid.ToString("X16",CultureInfo.InvariantCulture));
        }
        Map=String.Join(",",map);
        Options.Add(new RenderChoice(0,"CPU only","cpu",0));
    }

    internal RenderChoice Resolve(object preference)
    {
        // Prior releases wrote CPU = 0, Intel = 1 or NVIDIA = 2. Never
        // interpret a persisted number as a potentially reassigned DXGI slot.
        var match=preference switch {
            0=>Options[^1],
            1=>Options.FirstOrDefault(c=>c.Vendor==0x8086),
            2=>Options.FirstOrDefault(c=>c.Vendor==0x10de),
            string key=>Options.FirstOrDefault(c=>c.Preference==key),
            _=>null
        };
        return match??Default;
    }

    internal string ActiveName(int backend,int selected) =>
        backend==0 ? (selected==0?"CPU":"CPU fallback") :
        Options.FirstOrDefault(c=>c.Code==backend)?.Label??"Unknown GPU";
}
