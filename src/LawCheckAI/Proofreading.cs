using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace LawCheckAI;

public record ProofRule(string From,string To,string Category,string Source,bool SuggestOnly=false,bool Pattern=false);
public record LocalProofread(string Text,string Notes,int RulesApplied);
public static class Proofreading {
    const string Handbook="2025 행정업무운영 편람";
    const string Manual="2026 장애인단체 실무자매뉴얼 공문서 작성법";
    // Small, curated examples independently checked against the supplied pages.
    // These are lexical rules, not a comprehensive Korean spelling dictionary.
    static readonly ProofRule[] BuiltIn=[
        new("가야할지","가야 할지","띄어쓰기",Handbook+" 43쪽"),
        new("지원시","지원 시","띄어쓰기",Handbook+" 43쪽"),
        new("기관간","기관 간","띄어쓰기",Handbook+" 43쪽"),
        new("지방공무원 뿐만 아니라","지방공무원뿐만 아니라","띄어쓰기",Handbook+" 43쪽"),
        new("자전거열차운행","자전거 열차 운행","띄어쓰기",Handbook+" 43쪽"),
        new("비 공개","비공개","띄어쓰기",Handbook+" 44쪽"),
        new("재 교육","재교육","띄어쓰기",Handbook+" 44쪽"),
        new(@"(?<!\d)(\d+여)(명)","$1 $2","띄어쓰기",Manual+" 26쪽",Pattern:true),
        new("내일 쯤","내일쯤","띄어쓰기",Handbook+" 44쪽"),
        new("일주일 가량","일주일가량","띄어쓰기",Handbook+" 44쪽"),
        new("행정안전부장관","행정안전부 장관","띄어쓰기",Handbook+" 44쪽"),
        new("본제도","본 제도","띄어쓰기",Handbook+" 44쪽"),
        new("일제점검","일제 점검","띄어쓰기",Manual+" 27쪽"),
        new("주시기바랍니다","주시기 바랍니다","띄어쓰기","기본 공문 교정 규칙"),
        new("주십시요","주십시오","맞춤법","기본 공문 교정 규칙"),
        new("회계년도","회계 연도","맞춤법·띄어쓰기",Handbook+" 41쪽"),
        new("시설년도","시설 연도","맞춤법·띄어쓰기",Handbook+" 41쪽"),
        new("허가를 득하여","허가를 받아","권장 표현",Handbook+" 37쪽",true),
        new("적의 조치하기 바람","적절히 조치하기 바랍니다","권장 표현",Handbook+" 41쪽",true),
        new("만전을 기해 나갈","최선을 다할","권장 표현",Manual+" 28쪽",true),
        new("전화로 문의 바람","전화로 문의하기 바랍니다","권장 표현",Handbook+" 47쪽",true),
        new(@"(?<!\d)(\d+억)(달러)","$1 $2","단위 띄어쓰기",Handbook+" 43쪽",Pattern:true),
        new(@"(?<!\d)(\d+만)(톤)","$1 $2","단위 띄어쓰기",Handbook+" 43쪽",Pattern:true),
        new(@"(?<!\d)(\d{4}\.\s*\d{1,2}\.\s*\d{1,2})(?=\([월화수목금토일]\))","$1.","날짜 표기",Handbook+" 44쪽",Pattern:true),
        new(@"(?m)^([1-9]\d*\.)(?=[가-힣])","$1 ","항목 기호 띄어쓰기",Handbook+" 53쪽",Pattern:true)
    ];
    public static int BuiltInCount=>BuiltIn.Count(r=>r.From!=r.To||r.Pattern);
    // User-supplied exact phrases: always suggestions, never silently alter a formal name.
    public static ProofRule[] ParseUser(string? input){
        if(string.IsNullOrWhiteSpace(input))return [];
        if(input.Length>24000)throw new InvalidOperationException("사용자 사전은 24,000자까지 저장할 수 있습니다.");
        var result=new List<ProofRule>();
        int line=0;
        foreach(var raw in input.Replace("\r\n","\n").Replace('\r','\n').Split('\n')){
            line++;
            if(string.IsNullOrWhiteSpace(raw))continue;
            var pair=raw.Split("=>",StringSplitOptions.None);
            if(pair.Length!=2)throw new InvalidOperationException($"사용자 사전 {line}행: 원문 => 권장 표현 형식으로 입력하세요.");
            string from=pair[0].Trim(),to=pair[1].Trim();
            if(from.Length is <2 or >120||to.Length is <1 or >160||from==to||Commands.Sensitive(from+" "+to)||
                (from+to).Any(char.IsControl)||Reviewer.SafeProofread(from,to)=="")
                throw new InvalidOperationException($"사용자 사전 {line}행: 표현 길이, 개인정보, 수치·법령명 보존을 확인하세요.");
            if(result.Any(r=>r.From==from))throw new InvalidOperationException($"사용자 사전 {line}행: 중복 원문입니다.");
            result.Add(new(from,to,"사용자 권장 표현","사용자 사전",true));
            if(result.Count>300)throw new InvalidOperationException("사용자 사전은 최대 300개입니다.");
        }
        return result.ToArray();
    }
    static readonly Regex Protected=new("「[^」]*」|『[^』]*』|“[^”]*”|‘[^’]*’|\"[^\"\\r\\n]*\"|https?://[^\\s]+",RegexOptions.Compiled);
    // Exact word/phrase boundaries: permit common Korean suffixes only when the rule explicitly contains them.
    static bool Boundary(string doc,int start,int len,ProofRule r){
        if(r.Pattern)return start==0||!char.IsLetterOrDigit(doc[start-1]);
        int end=start+len;
        bool left=start==0||!char.IsLetterOrDigit(doc[start-1]);
        bool right=end==doc.Length||!char.IsLetterOrDigit(doc[end])||
            new[]{"을","를","이","가","의","에","은","는","도","과","와","으로","로","에서","에게","부터","까지","하고","하며","입니다","이다"}.Any(t=>doc.AsSpan(end).StartsWith(t.AsSpan(),StringComparison.Ordinal)&&(end+t.Length==doc.Length||!char.IsLetterOrDigit(doc[end+t.Length])));
        return left&&right;
    }
    public static LocalProofread Apply(string doc,string? userRules){
        if(string.IsNullOrWhiteSpace(doc)||doc.Length>30000||Commands.Sensitive(doc))return new(doc,"",0);
        var rules=BuiltIn.Concat(ParseUser(userRules)).Where(r=>r.From!=r.To||r.Pattern).OrderByDescending(r=>r.From.Length).ToArray();
        var protectedSpans=Protected.Matches(doc).Cast<Match>().ToArray();
        var edits=new List<(int Index,int Length,string To,ProofRule Rule,string From)>();
        var suggestions=new List<string>();
        foreach(var rule in rules){
            var regex=new Regex(rule.Pattern?rule.From:Regex.Escape(rule.From),RegexOptions.CultureInvariant);
            foreach(Match m in regex.Matches(doc)){
                if(!Boundary(doc,m.Index,m.Length,rule)||protectedSpans.Any(p=>p.Index<m.Index+m.Length&&m.Index<p.Index+p.Length))continue;
                var to=rule.Pattern?m.Result(rule.To):rule.To;
                if(rule.SuggestOnly){suggestions.Add($"{rule.Category}: {m.Value} → {to} ({rule.Source})");continue;}
                if(edits.Any(e=>e.Index<m.Index+m.Length&&m.Index<e.Index+e.Length))continue;
                edits.Add((m.Index,m.Length,to,rule,m.Value));
            }
        }
        string text=doc;
        foreach(var e in edits.OrderByDescending(e=>e.Index))text=text.Remove(e.Index,e.Length).Insert(e.Index,e.To);
        if(Reviewer.SafeProofread(doc,text)==""){edits.Clear();text=doc;}
        var notes=edits.OrderBy(e=>e.Index).Select(e=>$"{e.Rule.Category}: {e.From} → {e.To} ({e.Rule.Source})").Concat(suggestions).Distinct().ToArray();
        return new(text,string.Join("\n",notes.Take(24))+(notes.Length>24?$"\n외 {notes.Length-24}개 항목":""),edits.Count);
    }
}
public static class WritingReference {
    public static GuidelineIndex Shared {get;}=new(Path.Combine(Settings.Root,"writing-reference"));
    public static async Task<GuidelineEvidence[]> Find(string folder,string doc,CancellationToken ct,GuidelineIndex? index=null){
        if(string.IsNullOrWhiteSpace(folder))return [];
        // No user text in the search index query or logs; choose a small topic-specific reference set.
        string query="맞춤법 띄어쓰기 문장 표현 공공언어";
        if(Regex.IsMatch(doc,@"(?:^|\n)\s*(?:\d+\.|[가-하]\.)|붙임|끝\."))query+=" 항목 기호 문서 작성";
        if(Regex.IsMatch(doc,@"\d"))query+=" 숫자 날짜 금액 표시";
        var found=await (index??Shared).SearchAsync(folder,query,ct);
        return found.Sources.Where(s=>GuidelineIndex.ResolveFile(folder,s)!=null&&Regex.IsMatch(s.Text,@"맞춤법|띄어\s*쓰기|공공언어|문장|항목\s*기호|날짜|금액")).Take(3).ToArray();
    }
}
