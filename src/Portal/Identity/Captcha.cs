using System.Security.Cryptography;
using System.Text;

namespace Intraportal;

public sealed class Captcha(TimeProvider clock)
{
    private readonly Dictionary<string,(string Name,string Code,DateTimeOffset End)> entries=new();
    // Use vector paths rather than fonts or plaintext. Omit lookalikes such as 0/O, 1/I and 5/S.
    private static readonly Dictionary<char,string> Glyphs = new()
    {
        ['2']="M2 5C4 -4 19 -1 16 8Q15 11 2 25H17",
        ['3']="M2 3Q17 -5 16 6Q15 12 7 12Q18 11 16 20Q14 28 2 23",
        ['4']="M14 25V0L1 17H18",
        ['5']="M16 0H3L2 12Q17 7 16 18Q15 29 1 23",
        ['6']="M14 0Q2 3 2 16C2 29 18 28 17 17C16 9 7 10 2 14",
        ['7']="M1 1H17L7 25M5 12H16",
        ['8']="M9 12C-1 8 1 0 9 0S19 8 9 12C-2 16 0 25 9 25S20 16 9 12",
        ['9']="M3 25Q16 23 16 8C16 -3 1 -3 1 7C1 16 12 16 16 11",
        ['A']="M1 25L9 0L17 25M4 16H14",
        ['C']="M16 4C12 -3 2 -1 2 9V16C2 26 12 28 16 21",
        ['D']="M2 0H7Q16 0 16 10V15Q16 25 7 25H2Z",
        ['E']="M16 0H2V25H16M2 12H13",
        ['F']="M16 0H2V25M2 12H13",
        ['H']="M2 0V25M16 0V25M2 12H16",
        ['J']="M5 0H16M14 0V18C14 27 2 27 2 18",
        ['K']="M2 0V25M16 0L2 14M8 8L17 25",
        ['M']="M1 25V0L9 15L17 0V25",
        ['N']="M2 25V0L16 25V0",
        ['P']="M2 25V0H9C19 0 19 13 9 13H2",
        ['R']="M2 25V0H9C19 0 19 13 9 13H2M9 13L17 25",
        ['T']="M1 0H17M9 0V25",
        ['U']="M2 0V17C2 28 16 28 16 17V0",
        ['V']="M1 0L9 25L17 0",
        ['W']="M0 0L4 25L9 10L14 25L18 0",
        ['X']="M1 0L17 25M1 25L17 0",
        ['Y']="M1 0L9 13L17 0M9 13V25"
    };
    private static readonly string Alphabet = new(Glyphs.Keys.ToArray());
    public object Create(string name)
    {
        var id=Guid.NewGuid().ToString("N");
        string code;
        do { code=RandomNumberGenerator.GetString(Alphabet,5); }
        while(!code.Any(char.IsAsciiDigit) || !code.Any(char.IsAsciiLetter));
        lock(entries)
        {
            var now=clock.GetUtcNow();
            foreach(var k in entries.Where(p=>p.Value.End<=now).Select(p=>p.Key).ToArray())entries.Remove(k);
            Check.Require(entries.Count<1024,"验证码请求过多，请稍后再试",429);
            entries[id]=(name,code,now.AddMinutes(2));
        }
        int R(int a,int b)=>RandomNumberGenerator.GetInt32(a,b);
        var svg=new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' width='152' height='48' viewBox='0 0 152 48'><rect width='152' height='48' rx='8' fill='#ebf3fc'/>");
        for(int i=0;i<48;i++)
            svg.Append($"<circle cx='{R(0,151)}' cy='{R(0,48)}' r='1.2' fill='#9ec5ce'/>");
        var colors=new[]{"#235b7e","#23507f","#433c78","#255955"};
        for(int i=0;i<code.Length;i++)
            svg.Append($"<path transform='translate({10+28*i} {R(8,15)}) rotate({R(-12,13)} 9 12)' stroke='{colors[R(0,4)]}' stroke-width='3.2' stroke-linecap='round' stroke-linejoin='round' fill='none' d='{Glyphs[code[i]]}'/>");
        for(int i=0;i<3;i++)svg.Append($"<path d='M0 {R(5,42)} Q80 {R(0,49)} 152 {R(5,42)}' fill='none' stroke='#658cac' stroke-opacity='.45'/>");
        svg.Append("</svg>");
        return new {required=true,id,image="data:image/svg+xml;base64,"+Convert.ToBase64String(Encoding.UTF8.GetBytes(svg.ToString()))};
    }
    public bool Consume(string name,string? id,string? answer)
    {
        lock(entries) return id!=null && entries.Remove(id,out var item) && item.Name==name &&
            item.End>clock.GetUtcNow() && item.Code.Equals(answer?.Trim(),StringComparison.OrdinalIgnoreCase);
    }
}
