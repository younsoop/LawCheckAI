using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
namespace LawCheckAI;

// Only formatting metadata is retained, never the source clipboard RTF.
public record EditorStyle(double? Points=null,string? Font=null,int? Foreground=null,int? Background=null,int? TextWidth=null){
    public static readonly EditorStyle Empty=new();
    public double BodyPoints=>Points is double p&&double.IsFinite(p)&&p>=6&&p<=32?Math.Max(9,p):10;
    public int Width=>TextWidth is int w&&w>=3600&&w<=18000?w:MmToTwips(170);
    public bool HasWidth=>TextWidth is int w&&w>=3600&&w<=18000;
    public static string SafeWidthMode(string? mode)=>mode is "auto" or "portrait" or "landscape" or "custom"?mode:"auto";
    public static int SafeWidthMm(int mm)=>Math.Clamp(mm,65,300);
    public static int MmToTwips(int mm)=>(int)Math.Round(mm*1440.0/25.4);
    public EditorStyle ForWidth(string? mode,int customMm){
        return SafeWidthMode(mode) switch {
            "portrait"=>this with{TextWidth=MmToTwips(170)},
            "landscape"=>this with{TextWidth=MmToTwips(257)},
            "custom"=>this with{TextWidth=MmToTwips(SafeWidthMm(customMm))},
            _=>this
        };
    }
    public string Face=>string.IsNullOrWhiteSpace(Font)||Font.Length>80||Font.Any(c=>!(char.IsLetterOrDigit(c)||c==' '||c=='-'||c=='_'))?"Malgun Gothic":Font;
    public EditorStyle Merge(EditorStyle other)=>new(Points??other.Points,Font??other.Font,Foreground??other.Foreground,Background??other.Background,TextWidth??other.TextWidth);
    public static string OutputFormat(string process,string requested){
        if(process.Equals("notepad",StringComparison.OrdinalIgnoreCase))return "text";
        if(process.Equals("EXCEL",StringComparison.OrdinalIgnoreCase))return requested=="text"?"text":"excel-html";
        return requested;
    }
    // UIA returns COLORREF (BGR), while our palette stores RGB.
    public static int? FromColorRef(int value)=>value<0||value>0xffffff?null:((value&255)<<16)|(value&0xff00)|((value>>16)&255);
    public static double Contrast(int a,int b){
        static double L(int c){
            static double C(int x){double n=x/255.0;return n<=0.04045?n/12.92:Math.Pow((n+0.055)/1.055,2.4);}
            return .2126*C((c>>16)&255)+.7152*C((c>>8)&255)+.0722*C(c&255);
        }
        double x=L(a),y=L(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    const string Control=@"(?<!\\)\\";
    // Conservative RTF metadata extraction. Clipboard providers may omit or synthesize page settings.
    // Mixed font sizes/colors are not inferred as a single formatting value.
    public static EditorStyle FromRtf(string? rtf){
        if(string.IsNullOrWhiteSpace(rtf)||rtf.Length>2_000_000||!rtf.StartsWith(@"{\rtf",StringComparison.Ordinal))return Empty;
        static int? Unique(string s,string name){
            var values=Regex.Matches(s,Control+name+@"(-?\d+)(?![\d])").Cast<Match>()
                .Select(m=>int.TryParse(m.Groups[1].Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out var n)?(int?)n:null).Distinct().Take(2).ToArray();
            return values.Length==1?values[0]:null;
        }
        int? width=null;
        var pw=Unique(rtf,"paperw");var ph=Unique(rtf,"paperh");var left=Unique(rtf,"margl");var right=Unique(rtf,"margr");
        if(pw is int p&&ph is int h&&left is int l&&right is int r&&p is >=5000 and <=25000&&h is >=5000 and <=25000&&l is >=0 and <=6000&&r is >=0 and <=6000){
            // Some producers set landscape without swapping the paper dimensions.
            if(Regex.IsMatch(rtf,Control+@"landscape(?![a-z])")&&p<h)p=h;
            int available=p-l-r;
            if(available>=3600&&available<=18000)width=available;
        }
        var size=Unique(rtf,"fs");
        var colors=new List<int?>{null};
        var colorTable=Regex.Match(rtf,@"\{\\colortbl([^}]*)\}");
        if(colorTable.Success){
            colors.Clear();
            foreach(string item in colorTable.Groups[1].Value.Split(';').SkipLast(1).Take(256)){
                var match=Regex.Match(item,@"\\red(\d{1,3})\\green(\d{1,3})\\blue(\d{1,3})");
                if(match.Success&&int.TryParse(match.Groups[1].Value,out int rr)&&int.TryParse(match.Groups[2].Value,out int gg)&&int.TryParse(match.Groups[3].Value,out int bb)&&rr<=255&&gg<=255&&bb<=255)colors.Add((rr<<16)|(gg<<8)|bb);
                else colors.Add(null);
            }
        }
        int? Color(int? index)=>index is int i&&i>=0&&i<colors.Count?colors[i]:null;
        // Prefer explicit character background; do not mistake table/paragraph styling for page colors.
        var fg=Color(Unique(rtf,"cf"));var bg=Color(Unique(rtf,"highlight"))??Color(Unique(rtf,"cb"));
        // If the font table contains only one simple face, retain it. Mixed
        // fonts or encoded/nontrivial font tables fall back to the display font.
        var faces=Regex.Matches(rtf,@"\\f\d+\\f(?:nil|roman|swiss|modern)(?:\\fcharset\d+)? ([\p{L}\p{N} _-]{1,80});").Cast<Match>().Select(m=>m.Groups[1].Value.Trim()).Distinct().Take(2).ToArray();
        return new EditorStyle(size is >=12 and <=64?size.Value/2.0:null,faces.Length==1?faces[0]:null,fg,bg,width);
    }
    // HTML text is never rendered: only unique numeric CSS style attributes are
    // read, without opening links, images or files. Conflicting values fall back.
    public static EditorStyle FromHtml(string? html){
        if(string.IsNullOrWhiteSpace(html)||html.Length>2_000_000)return Empty;
        string? Unique(string pattern){
            var values=Regex.Matches(html,pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)
                .Cast<Match>().Select(m=>m.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            return values.Length==1?values[0]:null;
        }
        double? points=null;
        var fontSize=Unique(@"(?<![\w-])font-size\s*:\s*(\d+(?:\.\d+)?\s*(?:pt|px))(?![\w])");
        if(fontSize!=null){
            bool px=fontSize.EndsWith("px",StringComparison.OrdinalIgnoreCase);
            if(double.TryParse(fontSize[..^2].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out double p)){if(px)p*=0.75;if(p is >=6 and <=32)points=p;}
        }
        int? ReadColor(string name){
            var hex=Unique(@"(?<![\w-])"+name+@"\s*:\s*#([0-9a-f]{6})(?![0-9a-f])");
            return hex!=null&&int.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var c)?c:null;
        }
        return new(points,null,ReadColor("color"),ReadColor("background-color"),null);
    }

}
