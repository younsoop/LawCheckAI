using System;
using System.Linq;
using System.Text.RegularExpressions;
namespace LawCheckAI;

public record InlineInput(string Command,string Text,bool HasMarker,bool WantsFull,string Marker);
public static class InlineCommands {
    // Handles both prefix and suffix commands, including a mode immediately followed by Korean text.
    public static InlineInput Split(string raw,bool full=false,string defaultCommand="쳇근거_"){
        raw??="";
        var matches=Regex.Matches(raw,@"(?:쳇전문_)?(?:쳇근거_|쳇공문_)|쳇전문_|쳇_");
        if(matches.Count==0)return new((full?"쳇전문_":"")+Settings.SafeDefaultCommand(defaultCommand),raw.Trim(),false,full,"");
        var m=matches[matches.Count-1];
        var tail=raw[(m.Index+m.Length)..];
        if(m.Value.EndsWith("쳇근거_",StringComparison.Ordinal)||m.Value.EndsWith("쳇공문_",StringComparison.Ordinal)){
            bool grounds=m.Value.EndsWith("쳇근거_",StringComparison.Ordinal);
            full|=m.Value.StartsWith("쳇전문_",StringComparison.Ordinal);
            string main=(full?"쳇전문_":"")+(grounds?"쳇근거_":"쳇공문_");
            string arg=tail.Trim();
            string before=raw[..m.Index].Trim();
            var parts=arg.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            bool citation=parts.Length>0&&parts.All(x=>Commands.Cite(x) is Citation a&&Regex.IsMatch(a.Name,@"(?:법|법률|시행령|시행규칙|조례|규칙|고시)$"));
            // The new grounds marker explicitly opts into public search terms only for a short standalone expression.
            if(grounds&&before.Length==0&&(citation||LawDiscovery.IsPublicKeywordQuery(arg)))
                return new(main+arg,"",true,full,raw[m.Index..]);
            return new(main,(raw[..m.Index]+tail).Trim(),true,full,m.Value);
        }
        int space=tail.Length-tail.TrimStart(' ','\t').Length;
        var rest=tail[space..];
        var mode=Commands.Names.OrderByDescending(n=>n.Length).FirstOrDefault(n=>rest.StartsWith(n,StringComparison.Ordinal))??"";
        int length=m.Length+(mode.Length==0?0:space+mode.Length);
        var marker=raw.Substring(m.Index,length);
        var after=raw[(m.Index+length)..].TrimStart(' ','\t');
        full|=m.Value=="쳇전문_"||mode=="전체검증";
        var cmd=(full?"쳇전문_":"쳇_")+mode;
        // A direct law citation is a command argument, never silently taken from a longer prose passage.
        bool singleLine=!after.Contains('\n')&&!after.Contains('\r');
        var segments=after.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        bool direct=singleLine&&segments.Length>0&&segments.All(x=>Commands.Cite(x) is Citation a&&
            Regex.IsMatch(a.Name,@"(?:법|법률|시행령|시행규칙|조례|규칙|고시)$"));
        if((direct&&(mode==""||mode=="조문조회"||mode=="법령검증"))||(mode=="법령검색"&&singleLine&&after.Length<=100&&Regex.IsMatch(after,@"^[가-힣 ,;/·ㆍ]+$")&&after.Split(new[]{',',';','/','·','ㆍ'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).All(t=>Commands.Normalize(t).Length is >=2 and <=16))){
            return new(cmd+(mode==""?"":" ")+after,raw[..m.Index].Trim(),true,full,raw[m.Index..]);
        }
        return new(cmd,(raw[..m.Index]+after).Trim(),true,full,marker);
    }
    public static string RemoveFromDocument(string document,string marker){
        if(string.IsNullOrEmpty(marker))return document.Trim();
        var i=document.LastIndexOf(marker,StringComparison.Ordinal);
        return i<0?document.Trim():document.Remove(i,marker.Length).Trim();
    }
}
