using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace LawCheckAI;

public record ProofRule(string From,string To,string Category,string Source,bool SuggestOnly=false,bool Pattern=false,bool BoundaryFree=false);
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
        new("가장역할","가장 역할","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("전배우자","전 배우자","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("하게되었음","하게 되었음","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("하게되었고","하게 되었고","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("어려움 뿐만 아니라","어려움뿐만 아니라","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("악화 되었고","악화되었고","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("악화 되었음","악화되었음","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("몇십년째","몇십 년째","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("수십년째","수십 년째","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("산지 오래 되었다고","산 지 오래되었다고","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("산지 오래되었다고","산 지 오래되었다고","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("오래 되었다고","오래되었다고","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("오래 되었음","오래되었음","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("살펴 본","살펴본","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("둔적이","둔 적이","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("한적이","한 적이","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("등•초본","등·초본","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("등ㆍ초본","등·초본","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("인족공제내역","인적공제 내역","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("인족공제","인적공제","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("인적공제내역","인적공제 내역","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("통장거래내역","통장 거래 내역","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("거래내역","거래 내역","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("등록내역","등록 내역","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("제출내역","제출 내역","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("확인결과","확인 결과","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("특이사항","특이 사항","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("소명자료","소명 자료","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("정비대상자","정비 대상자","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("확인대상자","확인 대상자","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("소득변동","소득 변동","띄어쓰기","기본 공문 교정 규칙"),
        new("상세내역","상세 내역","띄어쓰기","기본 공문 교정 규칙"),
        new("수용여부","수용 여부","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("처리결과","처리 결과","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("검토결과","검토 결과","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("확인하였슴니다","확인하였습니다","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("하였슴니다","하였습니다","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("확인하였읍니다","확인하였습니다","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("제출하였읍니다","제출하였습니다","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new("되었읍니다","되었습니다","맞춤법·띄어쓰기","기본 공문 교정 규칙"),
        new(@"(?<=[가-힣])[ \t]*,[ \t]*(?=[가-힣])",", ","문장부호","기본 공문 교정 규칙",Pattern:true,BoundaryFree:true),
        new("일용일을","일용직 일을","권장 표현","기본 공문 교정 규칙",true),
        new("허가를 득하여","허가를 받아","권장 표현",Handbook+" 37쪽",true),
        new("적의 조치하기 바람","적절히 조치하기 바랍니다","권장 표현",Handbook+" 41쪽",true),
        new("만전을 기해 나갈","최선을 다할","권장 표현",Manual+" 28쪽",true),
        new("전화로 문의 바람","전화로 문의하기 바랍니다","권장 표현",Handbook+" 47쪽",true),
        new(@"(?<!\d)(\d+억)(달러)","$1 $2","단위 띄어쓰기",Handbook+" 43쪽",Pattern:true),
        new(@"(?<!\d)(\d+만)(톤)","$1 $2","단위 띄어쓰기",Handbook+" 43쪽",Pattern:true),
        new(@"(?<!\d)(\d{4}\.\s*\d{1,2}\.\s*\d{1,2})(?=\([월화수목금토일]\))","$1.","날짜 표기",Handbook+" 44쪽",Pattern:true),
        new(@"(?<!\d)(\d{4})\.\s*(\d{1,2})\.\s*(\d{1,2})\.(?=\([월화수목금토일]\))","$1. $2. $3.","날짜 띄어쓰기","기본 공문 교정 규칙",Pattern:true),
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
        if(r.BoundaryFree)return true;
        if(r.Pattern)return start==0||!char.IsLetterOrDigit(doc[start-1]);
        int end=start+len;
        bool left=start==0||!char.IsLetterOrDigit(doc[start-1]);
        bool right=end==doc.Length||!char.IsLetterOrDigit(doc[end])||
            new[]{"을","를","이","가","의","에","은","는","도","과","와","으로","로","에서","에게","부터","까지","하고","하며","입니다","이다","임","이며","이었음","였음"}.Any(t=>doc.AsSpan(end).StartsWith(t.AsSpan(),StringComparison.Ordinal)&&(end+t.Length==doc.Length||!char.IsLetterOrDigit(doc[end+t.Length])));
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
                if(to==m.Value)continue;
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
// Keep each original line, indentation, bullet and separator in place. Long lines
// are divided only at whitespace outside quoted literals; remaining sections survive failures.
public record SegmentedProofread(string Text,int Total,int Completed,string Reason);
public static class ProofreadSegments {
    const int MaxChars=420, MaxCalls=8;
    static readonly Regex Quoted=new(@"「[^」]*」|『[^』]*』|“[^”]*”|‘[^’]*’|""[^""\r\n]*""|https?://[^\s]+",RegexOptions.Compiled);
    static readonly Regex Bullet=new(@"^\s*(?:[-•●○■□◆※]|[0-9]+[.)]|[가-하][.)])\s*");
    static List<(string Text,bool Review)> Split(string text){
        var result=new List<(string,bool)>();
        foreach(var line in Regex.Split(text,@"(\r\n|\n|\r)")){
            if(string.IsNullOrWhiteSpace(line)){result.Add((line,false));continue;}
            int first=line.Length-line.TrimStart().Length;
            var bullet=Bullet.Match(line);
            if(bullet.Success)first=Math.Max(first,bullet.Length);
            if(first>0)result.Add((line[..first],false));
            string rest=line[first..];
            while(rest.Length>MaxChars){
                var protectedSpans=Quoted.Matches(rest).Cast<Match>().ToArray();
                int cut=MaxChars;
                while(cut>0&&(!char.IsWhiteSpace(rest[cut])||protectedSpans.Any(m=>m.Index<cut&&cut<m.Index+m.Length)))cut--;
                if(cut==0){result.Add((rest,false));rest="";break;}
                result.Add((rest[..cut].TrimEnd(),true));
                int end=rest[..cut].TrimEnd().Length;
                while(cut<rest.Length&&char.IsWhiteSpace(rest[cut]))cut++;
                result.Add((rest[end..cut],false));rest=rest[cut..];
            }
            if(rest.Length>0){
                var trimmed=rest.TrimEnd();
                if(trimmed.Length>0)result.Add((trimmed,true));
                if(trimmed.Length<rest.Length)result.Add((rest[trimmed.Length..],false));
            }
        }
        return result;
    }
    // Reject major omissions/rewrites, extra lines or changed protected literal content.
    // Mechanical guard only: not a guarantee of semantic equivalence.
    public static (string Text,string Reason) Validate(string original,string? candidate){
        var checkedText=Reviewer.CheckProofread(original,candidate);
        if(checkedText.Text=="")return checkedText;
        string corrected=checkedText.Text;
        if(original.Trim()==corrected)return checkedText;
        if(Regex.Matches(original,@"\r\n|\n|\r").Count!=Regex.Matches(corrected,@"\r\n|\n|\r").Count)return ("","줄바꿈 구조 변경");
        if(!Quoted.Matches(original).Select(m=>m.Value).SequenceEqual(Quoted.Matches(corrected).Select(m=>m.Value)))return ("","인용문 또는 URL 변경");
        string Compact(string value)=>string.Concat(value.Where(char.IsLetterOrDigit));
        string a=Compact(original),b=Compact(corrected);
        int allowed=Math.Max(2,(int)Math.Ceiling(a.Length*0.15));
        if(Math.Abs(a.Length-b.Length)>allowed||a.Length>600||b.Length>650)return ("","문장 내용이 지나치게 변경됨");
        var previous=Enumerable.Range(0,b.Length+1).ToArray();var current=new int[b.Length+1];
        for(int i=1;i<=a.Length;i++){
            current[0]=i;
            for(int j=1;j<=b.Length;j++)current[j]=Math.Min(Math.Min(current[j-1]+1,previous[j]+1),previous[j-1]+(a[i-1]==b[j-1]?0:1));
            (previous,current)=(current,previous);
        }
        return previous[b.Length]>allowed?("","문장 내용이 지나치게 변경됨"):checkedText;
    }
    public static async Task<SegmentedProofread> RunAsync(string baseline,Func<string,CancellationToken,Task<string>> ask,CancellationToken ct,Action<string>? progress=null){
        var parts=Split(baseline);int total=parts.Count(p=>p.Review||p.Text.Length>MaxChars),completed=0,calls=0;
        var output=new System.Text.StringBuilder();var reasons=new HashSet<string>();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(65));
        foreach(var part in parts){
            ct.ThrowIfCancellationRequested();
            string value=part.Text;
            if(!part.Review){if(value.Length>MaxChars)reasons.Add("분할하기 어려운 긴 구간");output.Append(value);continue;}
            if(calls>=MaxCalls||deadline.IsCancellationRequested){reasons.Add("구간 수 또는 시간 한도");output.Append(value);continue;}
            calls++;progress?.Invoke($"AI 문장 교정 {calls}/{total} 구간");
            try{
                var candidate=await ask(value,deadline.Token);
                ct.ThrowIfCancellationRequested();
                var validated=Validate(value,candidate);
                if(validated.Text!=""){value=validated.Text;completed++;}
                else reasons.Add(validated.Reason);
            }catch(OperationCanceledException) when(!ct.IsCancellationRequested){reasons.Add("시간 초과");}
            catch(InvalidOperationException){reasons.Add("AI 응답 실패");}
            output.Append(value);
        }
        ct.ThrowIfCancellationRequested();
        return new(output.ToString(),total,completed,string.Join(" · ",reasons));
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
