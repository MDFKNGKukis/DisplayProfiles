using System.Text.RegularExpressions;

namespace DisplayProfiles;

public static partial class Catalog
{
    // The capabilities string is immutable and shared by snapshot copies.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string,HashSet<byte>> advertised=new();
    static bool Advertised(string caps,byte code)=>advertised.GetValue(caps,static s=>Parse(s).Keys.ToHashSet()).Contains(code);
    public static bool ProfileControl(Display d,byte code)=>code!=0xF9 && (d.IsInternal || code!=0x14);
    public static bool UserCode(byte code)=>code is 0x10 or 0x12 or 0x14 or 0x16 or 0x18 or 0x1A or 0x87 or 0x8A or 0xE0 or 0xEA or 0xF9;
    public static bool Allowed(Display d,byte code)=>code is 0x10 or 0x12 or 0x14 or 0x16 or 0x18 or 0x1A or 0x87 or 0x8A
        || Legion(d) && code is 0xE0 or 0xF9;
    public static int Order(byte code)=>code switch {0xF9=>0,0xEA=>1,0x14=>2,_=>code+3};
    public static bool Rgb(byte code)=>code is 0x16 or 0x18 or 0x1A;
    public static bool RgbLocked(Snapshot s)=>Legion(s.Monitor) &&
        (s.Find(0x14)?.Value!=11 || s.Find(0xF9)?.Value!=0);
    public static bool IsTestedFamily(Snapshot s)=>Legion(s.Monitor) &&
        s.Capabilities.Contains("04(4C 41 33 2E 33)",StringComparison.OrdinalIgnoreCase);
    public static bool Accepts(Snapshot s,byte code,uint value)
    {
        if(code==0x10 && s.Panel is { } panel && panel.Supports(panel.Percent))return false;
        var f=s.Find(code);
        if(!Allowed(s.Monitor,code) || f?.Value is null || f.Momentary ||
            !Advertised(s.Capabilities,code)) return false;
        if(IsTestedFamily(s) && code==0x14)
            return f.Options.Contains(6u) && f.Options.Contains(11u) && value is 6 or 11 && f.Value is 6 or 11;
        if(code is 0xE0 or 0xF9)
        {
            if(!s.Capabilities.Contains("04(4C 41 33 2E 33)",StringComparison.OrdinalIgnoreCase)) return false;
            return code==0xE0 ? f.Options.SequenceEqual(new uint[]{0,1,2}) && f.Value is 1 or 2 && value is 1 or 2
                : f.Options.SequenceEqual(new uint[]{0,1,2,3,4,5,6}) && f.Value<=2 && value<=2;
        }
        if(code==0x14) return f.Options.Contains(value) && f.Options.Contains(f.Value.Value) &&
            value is 1 or 5 or 6 or 8 or 11 && f.Value.Value is 1 or 5 or 6 or 8 or 11;
        return f.Options.Length==0 && f.Max is >0 and <=65535 && value<=f.Max && f.Value<=f.Max;
    }
    public static Dictionary<byte,uint[]> Parse(string caps)
    {
        var result=new Dictionary<byte,uint[]>();
        int i=caps.IndexOf("vcp(",StringComparison.OrdinalIgnoreCase);
        if(i<0) return result;
        i+=4;
        for(int depth=1;i<caps.Length;)
        {
            if(char.IsWhiteSpace(caps[i])) {i++; continue;}
            if(caps[i]==')') return result;
            if(i+2>caps.Length || !byte.TryParse(caps.AsSpan(i,2),System.Globalization.NumberStyles.HexNumber,null,out var code)) break;
            i+=2;
            while(i<caps.Length && char.IsWhiteSpace(caps[i])) i++;
            List<uint> opts=[];
            if(i<caps.Length && caps[i]=='(')
            {
                int start=++i;
                while(i<caps.Length && depth>0)
                {
                    if(caps[i]=='(') depth++;
                    if(caps[i]==')') depth--;
                    i++;
                }
                if(depth!=0) break;
                depth=1;
                foreach(Match hex in Regex.Matches(caps[start..(i-1)],@"\b[0-9A-Fa-f]{2}\b"))
                    opts.Add(Convert.ToUInt32(hex.Value,16));
            }
            result[code]=opts.ToArray();
        }
        return [];
    }
}
