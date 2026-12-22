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

public record LawSearchPlan(string[] Terms,string[][] Groups,string[]? PrimaryLaws=null,string[][]? Focus=null);
public record DiscoveryResult(List<Evidence> Sources,List<string> Warnings,bool Attempted);
public static class LawDiscovery {
    // Static PUBLIC legal vocabulary only. Never transmit arbitrary document prose.
    static readonly string[][] Vocabulary=[
        ["위반 건축물","불법건축물","불법건축","위반건축물","무허가건축물","무신고건축물","무허가건축","무신고건축","불법증축","무단증축"],
        ["원상회복","원상복구","원상복원"],["시정명령","시정조치","시정요구"],["해체","철거","강제철거","해체명령"],
        ["이행강제금"],["개발행위허가","무단형질변경","불법성토","불법절토"],["용도변경","무단용도변경"],
        ["수급자","기초생활수급자","기초생활보장","국민기초생활보장"],["생계급여"],["주거급여"],["의료급여"],["소득인정액"],
        ["부양의무자"],["확인조사"],["급여환수","비용징수","부정수급"],["긴급복지","긴급지원"],
        ["교정시설","교도소","구치소"],["개인정보","개인정보보호"],["행정대집행"],["행정처분"],["의견제출","사전통지"],
        ["도로점용","무단점용"],["농지전용","불법농지전용"],["산지전용","불법산지전용"],["공유재산"],["폐기물","불법투기"],
        ["장애인연금","장애인급여","장애수당","장애아동수당"],["기초연금"],["한부모가족","한부모양육비","한부모아동양육비","아동양육비"],["사회보장급여"],["장애인등록"],["공공임대주택"],
        ["건축허가","건축신고"],["임대차"],["정보공개"],["과태료"],["체납처분"],["행정심판"],["주민등록"]
    ];
    // Scope comes from explicit domain signals, never generic welfare terminology alone.
    static string[] PrimaryFamilies(string norm){
        var laws=new List<string>();
        void Add(string name,params string[] signals){
            if(signals.Any(x=>norm.Contains(Commands.Normalize(x),StringComparison.Ordinal)))
                laws.AddRange(new[]{name,name+" 시행령",name+" 시행규칙"});
        }
        Add("국민기초생활 보장법","국민기초생활보장","기초생활보장","기초생활수급자","생계급여");
        Add("의료급여법","의료급여");
        Add("주거급여법","주거급여");
        Add("기초연금법","기초연금");
        Add("장애인연금법","장애인연금","장애인급여");
        Add("장애인복지법","장애인복지","장애인급여","장애수당","장애아동수당");
        Add("한부모가족지원법","한부모가족","한부모양육비","한부모아동양육비","한부모");
        Add("긴급복지지원법","긴급복지");
        if(laws.Count==0&&norm.Contains("부양의무자"))Add("국민기초생활 보장법","부양의무자");
        return laws.Distinct().ToArray();
    }
    public static string Family(string name)=>Regex.Replace(Commands.Normalize(name),@"시행령$|시행규칙$","");
    public static string Family(Evidence source)=>Family(Commands.Cite(source.Label)?.Name??"");
    public static string[] Families(LawSearchPlan plan)=>(plan.PrimaryLaws??[]).Select(Family).Distinct().ToArray();
    static bool Scoped(LawSearchPlan plan)=>plan.PrimaryLaws is {Length:>0};
    static bool InScope(Evidence e,LawSearchPlan plan)=>!Scoped(plan)||
        plan.PrimaryLaws!.Any(n=>Commands.Normalize(n)==Commands.Normalize(Commands.Cite(e.Label)?.Name??""));
    static bool Generic(string term)=>term is "수급자" or "선정기준" or "지급액";
    static bool Matches(string normalized,string[] group)=>group.Any(t=>normalized.Contains(Commands.Normalize(t),StringComparison.Ordinal));
    public static LawSearchPlan Plan(string document,string explicitKeywords="",bool allowExplicit=false,DocumentIntent? intent=null){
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
        var primary=PrimaryFamilies(norm);
        // Action vocabulary (not dates or user prose) drives relevance across all named programs.
        if(primary.Length>0&&ReviewHints.IsBenefitChange(document+" "+explicitKeywords)){
            groups.Insert(0,["급여 변경","급여변경","급여의변경","복지급여의변경","지급액변경","변동","증액","감액","재결정"]);
            if(ReviewHints.HasAny(norm,"환수","반환","과오지급","과다지급","정산"))groups.Insert(0,["환수","반환","비용징수","과잉지급","과다지급","잘못지급"]);
        }
        if(primary.Length>0){
            if(norm.Contains("선정기준"))groups.Add(["선정기준","선정 기준"]);
            if(norm.Contains("지급액")||norm.Contains("급여액"))groups.Add(["지급액","급여액","급여 금액"]);
        }
        groups=groups.Take(primary.Length>0?12:6).ToList();
        string[][] focus=Families(new LawSearchPlan([],[],primary)).Length>1&&ReviewHints.IsBenefitChange(document+" "+explicitKeywords)?[]:ReviewHints.FocusTopics(document+" "+explicitKeywords);
        if(focus.Length>0&&primary.Length>0){
            // Use public topic vocabulary first; general program terms never outrank a specific question.
            groups=focus.Concat(groups).DistinctBy(g=>Commands.Normalize(g[0])).ToList();
        }
        else if(focus.Length>0){
            foreach(var topic in focus)
                if(!groups.Any(g=>g.Any(t=>topic.Any(f=>Commands.Normalize(t)==Commands.Normalize(f)))))groups.Add(topic);
        }
        // Extracted document phrases are only used locally; public API queries stay curated.
        if(focus.Length==0&&!(Families(new LawSearchPlan([],[],primary)).Length>1&&ReviewHints.IsBenefitChange(document+" "+explicitKeywords)))
            focus=DocumentIntentAnalyzer.Focus(document+" "+explicitKeywords,intent);
        return new(groups.Select(g=>g[0]).Distinct().Take(4).ToArray(),groups.ToArray(),primary,focus);
    }
    public static bool IsPublicKeywordQuery(string s){
        if(s.Length>100||Commands.Sensitive(s)||!Regex.IsMatch(s,@"^[가-힣 ,;/·ㆍ]+$"))return false;
        var terms=s.Split(new[]{',',';','/','·','ㆍ'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        return terms.Length is >=1 and <=4&&terms.All(t=>Commands.Normalize(t).Length is >=2 and <=16&&
            !Regex.IsMatch(t,@"(?:합니다|됩니다|바랍니다|하십시오|하오니|있습니다|입니다|하여|위하여|주세요|한다|된다)$"));
    }
    public static bool ShortKeywords(string s)=>s.Length<=80&&!s.Contains('\n')&&!s.Contains('\r')&&Regex.IsMatch(s,@"^[가-힣 \t,;/·ㆍ]+$")&&(s.Contains(',')||s.Contains(';')||s.Contains('/'))&&s.Split(new[]{',',';','/'},StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).All(t=>Commands.Normalize(t).Length is >=2 and <=16&&!Regex.IsMatch(t,@"(?:합니다|됩니다|바랍니다|하십시오|하오니|이며|이며서|하여|위하여)$"));
    public static bool Current(LawHit h)=>h.Effective.Length==8&&DateTime.TryParseExact(h.Effective,"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var d)&&d.Date<=DateTime.Today;
    public static bool InJurisdiction(LawHit h,string jurisdiction)=>h.Target!="ordin"||(!string.IsNullOrWhiteSpace(jurisdiction)&&
        (Commands.Normalize(h.Agency).Contains(Commands.Normalize(jurisdiction),StringComparison.Ordinal)||Commands.Normalize(h.Name).StartsWith(Commands.Normalize(jurisdiction),StringComparison.Ordinal)));
    public static int Score(Evidence e,LawSearchPlan plan){
        var text=Commands.Normalize(e.Text);var label=Commands.Normalize(e.Label);
        int score=0;
        foreach(var group in plan.Groups){
            if(Matches(text,group))score+=Generic(group[0])?5:8;
            if(group.Any(t=>label.Contains(Commands.Normalize(t),StringComparison.Ordinal)))score+=2;
        }
        if(plan.Groups.Any(g=>g[0] is "급여 변경" or "환수")){
            var header=text.Length>100?text[..100]:text;
            foreach(var g in plan.Groups.Where(g=>g[0] is "급여 변경" or "환수"))if(Matches(header,g))score+=24;
        }
        if(plan.Focus is {Length:>0}&&ReviewHints.TopicMatches(e.Text,plan.Focus,true))score+=40;
        if(Scoped(plan)&&InScope(e,plan)&&score>0){
            var title=Commands.Normalize(Commands.Cite(e.Label)?.Name??"");
            if(plan.PrimaryLaws!.Any(n=>!n.EndsWith("시행령")&&!n.EndsWith("시행규칙")&&Commands.Normalize(n)==title))score+=3;
        }
        return score;
    }
    static bool Relevant(Evidence e,LawSearchPlan plan){
        if(!InScope(e,plan)||!ReviewHints.TopicMatches(e.Text,plan.Focus??[],true))return false;
        if(!Scoped(plan))return Score(e,plan)>=5;
        var body=Commands.Normalize(e.Text);
        // Generic selection/payment/recipient matches cannot alone establish relevance.
        var actions=plan.Groups.Where(g=>g[0] is "급여 변경" or "환수").ToArray();
        if(actions.Length>0)return actions.Any(g=>Matches(body,g));
        if(plan.Focus is {Length:>0})return true;
        var substantive=plan.Groups.Where(g=>!Generic(g[0])).ToArray();
        return (substantive.Length==0?plan.Groups:substantive).Any(g=>Matches(body,g));
    }
    public static List<Evidence> Rank(IEnumerable<Evidence> evidence,LawSearchPlan plan,int limit=10){
        var ranked=evidence.Where(e=>Relevant(e,plan)).Select(e=>(e,score:Score(e,plan)))
            .GroupBy(x=>Commands.Normalize(x.e.Label)).Select(g=>g.OrderByDescending(x=>x.score).First())
            .OrderByDescending(x=>x.score).ThenBy(x=>x.e.Label,StringComparer.Ordinal).Select(x=>x.e).ToList();
        if(!Scoped(plan))return ranked.Take(limit).ToList();
        var families=Families(plan);
        if(families.Length>1){
            var picks=new List<Evidence>();
            var actionGroups=plan.Groups.Where(g=>g[0] is "급여 변경" or "환수").ToArray();
            foreach(var family in families){
                var bucket=ranked.Where(e=>Family(e)==family).ToList();
                foreach(var action in actionGroups){
                    var hit=bucket.FirstOrDefault(e=>Matches(Commands.Normalize(e.Text),action));
                    if(hit!=null&&!picks.Contains(hit))picks.Add(hit);
                }
                foreach(var hit in bucket.Take(2))if(picks.Count(e=>Family(e)==family)<2&&!picks.Contains(hit))picks.Add(hit);
            }
            // Round robin, so prolific legislation cannot crowd out another program.
            var result=new List<Evidence>();
            for(int round=0;round<2;round++)
                foreach(var family in families){
                    var item=picks.Where(e=>Family(e)==family).Skip(round).FirstOrDefault();
                    if(item!=null)result.Add(item);
                }
            return result.Take(Math.Max(limit,Math.Min(families.Length*2,16))).ToList();
        }
        // Reserve the strongest matching article of each primary Act before filling by relevance.
        var first=new List<Evidence>();
        foreach(var name in plan.PrimaryLaws!.Where(n=>!n.EndsWith("시행령")&&!n.EndsWith("시행규칙"))){
            var match=ranked.FirstOrDefault(e=>Commands.Normalize(Commands.Cite(e.Label)?.Name??"")==Commands.Normalize(name));
            if(match!=null)first.Add(match);
        }
        return first.Concat(ranked.Except(first)).Take(limit).ToList();
    }
    public static async Task<DiscoveryResult> Find(LawSearchPlan plan,string jurisdiction,
        Func<string,string,CancellationToken,Task<List<LawHit>>> search,
        Func<LawHit,CancellationToken,Task<XDocument>> get,CancellationToken ct,
        Func<string,CancellationToken,Task<LawHit>>? resolve=null){
        if(plan.Terms.Length==0)return new([],[],false);
        var warnings=new List<string>();var hits=new List<LawHit>();
        using var gate=new SemaphoreSlim(3);
        if(Scoped(plan)){
            var scopedDocs=await Task.WhenAll(plan.PrimaryLaws!.Select(async name=>{
                await gate.WaitAsync(ct);
                try{
                    LawHit hit;
                    if(resolve!=null)hit=await resolve(name,ct);
                    else{
                        var exact=(await search(name,"eflaw",ct)).Where(h=>h.Target=="eflaw"&&Current(h)&&Commands.Normalize(h.Name)==Commands.Normalize(name)).Distinct().ToList();
                        if(exact.Count!=1)throw new InvalidOperationException("정확한 현행 법령을 확정하지 못했습니다.");
                        hit=exact[0];
                    }
                    if(hit.Target!="eflaw"||!Current(hit)||Commands.Normalize(hit.Name)!=Commands.Normalize(name))
                        throw new InvalidOperationException("정확한 현행 법령명과 일치하지 않습니다.");
                    return (Sources:LawApi.ParseArticles(await get(hit,ct),hit,new Citation(hit.Name)),Error:"");
                }
                catch(OperationCanceledException){throw;}
                catch(InvalidOperationException ex){return (Sources:new List<Evidence>(),Error:name+": "+ex.Message);}
                catch(Exception){return (Sources:new List<Evidence>(),Error:name+": 원문 조회 실패");}
                finally{gate.Release();}
            }));
            foreach(var d in scopedDocs)if(d.Error!="")warnings.Add(d.Error);
            var ranked=Rank(scopedDocs.SelectMany(d=>d.Sources),plan);
            if(ranked.Count==0)warnings.Add("명시된 업무 분야에서 관련 원문을 확인하지 못했습니다. 다른 분야 법률로 확대하지 않았습니다.");
            return new(ranked,warnings.Distinct().ToList(),true);
        }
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
