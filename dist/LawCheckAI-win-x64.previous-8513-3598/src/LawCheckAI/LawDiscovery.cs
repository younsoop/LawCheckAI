using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
namespace LawCheckAI;

// Deterministic ordering, independent of the AI's proposal order.
public static class LawOrder {
    static int N(string s)=>int.TryParse(s,out int n)?n:0;
    static int Kind(string name)=>name.EndsWith("시행령")?1:name.EndsWith("시행규칙")?2:name.EndsWith("조례")?3:name.EndsWith("규칙")?4:name.EndsWith("고시")?5:0;
    static (int,int) Article(string s){var m=Regex.Match(s,@"^(\d+)조(?:의(\d+))?$");return (N(m.Groups[1].Value),N(m.Groups[2].Value));}
    public static List<Citation> Citations(IEnumerable<Citation> input)=>input.GroupBy(x=>Commands.Normalize(x.Label)).Select(g=>g.First())
        .OrderBy(x=>Kind(x.Name)).ThenBy(x=>Commands.Normalize(x.Name),StringComparer.Ordinal)
        .ThenBy(x=>Article(x.Article)).ThenBy(x=>N(x.Paragraph)).ThenBy(x=>N(x.Item)).ThenBy(x=>x.Subitem,StringComparer.Ordinal).ToList();
    public static List<Evidence> Evidence(IEnumerable<Evidence> input){
        return input.GroupBy(x=>Commands.Normalize(x.Label)).Select(g=>g.First())
            .Select(x=>(Item:x,C:Commands.Cite(x.Label)))
            .OrderBy(x=>x.C==null?99:Kind(x.C.Name)).ThenBy(x=>Commands.Normalize(x.C?.Name??x.Item.Label),StringComparer.Ordinal)
            .ThenBy(x=>Article(x.C?.Article??"")).ThenBy(x=>N(x.C?.Paragraph??"")).ThenBy(x=>N(x.C?.Item??"")).ThenBy(x=>x.C?.Subitem??"",StringComparer.Ordinal)
            .Select(x=>x.Item).ToList();
    }
    public static string RelatedLines(IEnumerable<Evidence> input)=>string.Join("\n",Evidence(input).Select((x,i)=>"  "+(i<14?"가나다라마바사아자차카타파하"[i].ToString():(i+1).ToString())+". "+x.Label));
}

public record LawSearchPlan(string[] Terms,string[][] Groups);
public record DiscoveryResult(List<Evidence> Sources,List<string> Warnings,bool Attempted);
public static class LawDiscovery {
    // Static PUBLIC legal vocabulary only. Never transmit arbitrary document prose.
    static readonly string[][] Vocabulary=[
        ["위반 건축물","불법건축물","불법건축","위반건축물","무허가건축물","무신고건축물","무허가건축","무신고건축","불법증축","무단증축"],
        ["원상회복","원상복구","원상복원"],["시정명령","시정조치","시정요구"],["해체","철거","강제철거","해체명령"],
        ["이행강제금"],["개발행위허가","무단형질변경","불법성토","불법절토"],["용도변경","무단용도변경"],
        ["수급자","기초생활수급자","기초생활보장"],["생계급여"],["주거급여"],["의료급여"],["소득인정액"],
        ["부양의무자"],["확인조사"],["급여환수","비용징수","부정수급"],["긴급복지","긴급지원"],
        ["교정시설","교도소","구치소"],["개인정보","개인정보보호"],["행정대집행"],["행정처분"],["의견제출","사전통지"],
        ["도로점용","무단점용"],["농지전용","불법농지전용"],["산지전용","불법산지전용"],["공유재산"],["폐기물","불법투기"],
        ["장애인연금"],["기초연금"],["한부모가족"],["사회보장급여"],["장애인등록"],["공공임대주택"],
        ["건축허가","건축신고"],["임대차"],["정보공개"],["과태료"],["체납처분"],["행정심판"],["주민등록"]
    ];
    public static LawSearchPlan Plan(string document,string explicitKeywords="",bool allowExplicit=false){
        string norm=Commands.Normalize(document+" "+explicitKeywords);
        var groups=Vocabulary.Where(g=>g.Any(t=>norm.Contains(Commands.Normalize(t),StringComparison.Ordinal))).Select(g=>g.ToArray()).ToList();
        // Public synonyms for the construction/remediation use case.
        if(groups.Any(g=>g[0]=="위반 건축물")&&groups.Any(g=>g[0]=="원상회복")&&!groups.Any(g=>g[0]=="시정명령"))groups.Add(["시정명령","시정조치"]);
        if(allowExplicit&&explicitKeywords.Length<=100&&!Commands.Sensitive(explicitKeywords)&&Regex.IsMatch(explicitKeywords,@"^[가-힣\s,;·ㆍ/]+$")){
            foreach(var segment in explicitKeywords.Split(new[]{',',';','/','·','ㆍ'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Take(4)){
                string t=Commands.Normalize(segment);
                if(t.Length is >=2 and <=16&&!groups.Any(g=>g.Any(x=>Commands.Normalize(x)==t)))groups.Add([segment]);
            }
        }
        groups=groups.Take(6).ToList();
        return new(groups.Select(g=>g[0]).Distinct().Take(4).ToArray(),groups.ToArray());
    }
    public static bool ShortKeywords(string s)=>s.Length<=80&&!s.Contains('\n')&&!s.Contains('\r')&&Regex.IsMatch(s,@"^[가-힣 \t,;/·ㆍ]+$")&&(s.Contains(',')||s.Contains(';')||s.Contains('/'))&&s.Split(new[]{',',';','/'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).All(t=>Commands.Normalize(t).Length is >=2 and <=16&&!Regex.IsMatch(t,@"(?:합니다|됩니다|바랍니다|하십시오|하오니|이며|이며서|하여|위하여)$"));
    public static bool Current(LawHit h)=>h.Effective.Length==8&&DateTime.TryParseExact(h.Effective,"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var d)&&d.Date<=DateTime.Today;
    public static bool InJurisdiction(LawHit h,string jurisdiction)=>h.Target!="ordin"||(!string.IsNullOrWhiteSpace(jurisdiction)&&
        (Commands.Normalize(h.Agency).Contains(Commands.Normalize(jurisdiction),StringComparison.Ordinal)||Commands.Normalize(h.Name).StartsWith(Commands.Normalize(jurisdiction),StringComparison.Ordinal)));
    public static int Score(Evidence e,LawSearchPlan plan){
        var text=Commands.Normalize(e.Text);var label=Commands.Normalize(e.Label);
        int score=0;
        foreach(var group in plan.Groups){
            if(group.Any(t=>text.Contains(Commands.Normalize(t),StringComparison.Ordinal)))score+=5;
            if(group.Any(t=>label.Contains(Commands.Normalize(t),StringComparison.Ordinal)))score+=2;
        }
        return score;
    }
    public static List<Evidence> Rank(IEnumerable<Evidence> evidence,LawSearchPlan plan,int limit=10)=>evidence
        .Select(e=>(e,score:Score(e,plan))).Where(x=>x.score>=5)
        .GroupBy(x=>Commands.Normalize(x.e.Label)).Select(g=>g.OrderByDescending(x=>x.score).First())
        .OrderByDescending(x=>x.score).ThenBy(x=>x.e.Label,StringComparer.Ordinal).Take(limit).Select(x=>x.e).ToList();
    public static async Task<DiscoveryResult> Find(LawSearchPlan plan,string jurisdiction,
        Func<string,string,CancellationToken,Task<List<LawHit>>> search,
        Func<LawHit,CancellationToken,Task<XDocument>> get,CancellationToken ct){
        if(plan.Terms.Length==0)return new([],[],false);
        var warnings=new List<string>();var hits=new List<LawHit>();
        using var gate=new SemaphoreSlim(3);
        var queries=(from term in plan.Terms from target in new[]{"eflaw","ordin"} select (term,target)).ToArray();
        var lists=await Task.WhenAll(queries.Select(async q=>{
            await gate.WaitAsync(ct);
            try{return (Hits:await search(q.term,q.target,ct),Error:"");}
            catch(OperationCanceledException){throw;}
            catch(InvalidOperationException ex){return (Hits:new List<LawHit>(),Error:"본문 검색("+q.target+"): "+ex.Message);}
            catch(Exception){return (Hits:new List<LawHit>(),Error:"본문 검색("+q.target+") 실패");}
            finally{gate.Release();}
        }));
        foreach(var l in lists){hits.AddRange(l.Hits.Where(h=>Current(h)&&InJurisdiction(h,jurisdiction)));if(l.Error!="")warnings.Add(l.Error);}
        // Separate national/local quotas so local candidates are not starved.
        var chosen=hits.GroupBy(h=>(h.Target,h.Id)).Select(g=>(Hit:g.First(),Count:g.Count()))
            .OrderByDescending(x=>x.Count).ToList();
        var selected=chosen.Where(x=>x.Hit.Target!="ordin").Take(6).Concat(chosen.Where(x=>x.Hit.Target=="ordin").Take(3)).Select(x=>x.Hit).ToArray();
        if(chosen.Count>selected.Length)warnings.Add("본문 검색은 관련 법령 최대 9개에서 조문을 비교했습니다. 검색 결과 전체를 확인한 것은 아닙니다.");
        var docs=await Task.WhenAll(selected.Select(async hit=>{
            await gate.WaitAsync(ct);
            try{return (Sources:LawApi.ParseArticles(await get(hit,ct),hit,new Citation(hit.Name)),Error:"");}
            catch(OperationCanceledException){throw;}
            catch(InvalidOperationException ex){return (Sources:new List<Evidence>(),Error:hit.Name+": "+ex.Message);}
            catch(Exception){return (Sources:new List<Evidence>(),Error:hit.Name+": 원문 조회 실패");}
            finally{gate.Release();}
        }));
        foreach(var d in docs)if(d.Error!="")warnings.Add(d.Error);
        return new(Rank(docs.SelectMany(d=>d.Sources),plan),warnings.Distinct().ToList(),true);
    }
}
