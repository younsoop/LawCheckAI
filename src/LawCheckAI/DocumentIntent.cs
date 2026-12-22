using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LawCheckAI;

// Extracted phrases are private local retrieval hints, NOT official citations or
// public API search queries. AI may choose only literal phrases from the document.
public sealed record DocumentIntent(string Purpose,string[] Concepts,string Method){
    public string[][] Topics=>Concepts.Select(x=>x.StartsWith("지방",StringComparison.Ordinal)&&x.EndsWith("위원회",StringComparison.Ordinal)&&x.Length>=7
        ?new[]{x,x[2..]}:new[]{x}).ToArray();
    public string Description=>"문서 목적: "+Purpose+(Concepts.Length>0?" · 핵심 개념: "+string.Join(" / ",Concepts):" · 핵심 개념 미특정")+" ("+Method+")";
}
public static class DocumentIntentAnalyzer {
    public const string Prompt="한국 행정문서의 검색 목적만 분석한다. 법률명, 날짜, 수치, 사람 이름, 기관명, 주소, 일반 업무 분야나 수급자 같은 넓은 단어는 빼고 구체적인 대상·행정행위의 핵심 명사구를 최대 4개 선택한다. concepts는 반드시 입력 문서에 연속해서 실제 존재하는 표현이며 새 단어를 만들지 않는다. 가장 구체적이고 중요한 주제를 먼저 둔다. 목적은 심의·의결 요청, 자료 확인·업무 협조, 급여 결정·변경, 신고·허가, 처분·조치, 통보·보고, 기타 중 하나. 법령 추천 또는 판단 금지. JSON {purpose,concepts:[문구]}.";
    static readonly string[] AllowedPurposes=["심의·의결 요청","자료 확인·업무 협조","급여 결정·변경","신고·허가","처분·조치","통보·보고","기타"];
    static readonly HashSet<string> Generic=new(StringComparer.Ordinal){
        "국민기초생활보장","기초생활보장","사회보장급여","생활보장사업","복지급여","수급자","대상자","보장기관","관련기관","관계기관","생활복지과","지방자치단체","복지대상자","확인사항","검토사항","관련근거","다음과같이","요청하고자","심의요청","자료요청","업무협조","제출서류","업무처리","확인조사","급여지급","신청서","처리절차","회신요청","해당사항","심의를요청","심의를요청하고자","자료확인","필요한자료","정기확인조사","생활보장","공통서식","급여대상자"
    };
    static string Clean(string doc)=>Commands.WithoutCitations(doc);
    static bool ValidConcept(string value,string normalized){
        var n=Commands.Normalize(value);
        return n.Length is >=4 and <=24&&Regex.IsMatch(value,@"\A[가-힣 ]+\z")&&!Generic.Contains(n)&&
            !Regex.IsMatch(n,@"(?:바랍니다|합니다|하고자|하오니|있습니다|입니다|의하여|따라|요청합니다)$")&&
            !Commands.Sensitive(value)&&normalized.Contains(n,StringComparison.Ordinal);
    }
    static string[] Select(IEnumerable<string> values,string doc){
        var normalized=Commands.Normalize(Clean(doc));
        var valid=values.Where(x=>ValidConcept(x,normalized)).Select(Commands.Normalize).Distinct().OrderByDescending(x=>x.Length).ToList();
        // A broad substring cannot open the relevance gate when a more specific phrase is available.
        return valid.Where(x=>!valid.Any(y=>y!=x&&y.Contains(x,StringComparison.Ordinal))).Take(4).ToArray();
    }
    static string RulePurpose(string doc){
        var n=Commands.Normalize(doc);
        if(ReviewHints.HasAny(n,"심의","의결","안건상정"))return "심의·의결 요청";
        return ReviewHints.Purpose(doc);
    }
    public static DocumentIntent Fallback(string doc){
        // Lexical fallback is intentionally conservative; compound administrative terms
        // remain useful without an AI subscription, model or network.
        var words=Regex.Matches(Clean(doc),@"[가-힣]{4,24}(?=\s|[,.;()「」]|$)").Select(m=>m.Value);
        var concepts=Select(words.Where(x=>Regex.IsMatch(x,@"(?:위원회|심사위원회|심의위원회|처분|명령|신고|허가|등록|검사|계약|기금|보상|승인|지정|계획|시설)$")),doc);
        return new(RulePurpose(doc),concepts,"로컬 규칙");
    }
    public static DocumentIntent FromResponse(string doc,JsonElement response){
        var fallback=Fallback(doc);
        if(response.ValueKind!=JsonValueKind.Object||!response.TryGetProperty("concepts",out var list)||list.ValueKind!=JsonValueKind.Array)return fallback;
        var concepts=Select(list.EnumerateArray().Take(12).Where(x=>x.ValueKind==JsonValueKind.String).Select(x=>x.GetString()??""),doc);
        if(concepts.Length==0)return fallback;
        // When a clear compound target exists, do not replace it with general AI wording.
        var merged=fallback.Concepts.Concat(concepts.Where(x=>!fallback.Concepts.Any(f=>x.Contains(f,StringComparison.Ordinal)||f.Contains(x,StringComparison.Ordinal)))).Distinct().Take(4).ToArray();
        var purpose=response.TryGetProperty("purpose",out var p)&&p.ValueKind==JsonValueKind.String?p.GetString()??"":"";
        if(ReviewHints.IsDataInquiry(doc)||!AllowedPurposes.Contains(purpose))purpose=fallback.Purpose;
        return new(purpose,merged,"로컬 AI 문구 확인");
    }
    public static async Task<DocumentIntent> Analyze(string doc,bool consent,string mode,Func<string,object,CancellationToken,Task<JsonElement>> ask,CancellationToken ct,Action<string>? report=null){
        ct.ThrowIfCancellationRequested();
        var fallback=Fallback(doc);
        // Known topics and multi-program change workflows already have a reviewed search plan.
        // Use the free local model once for unknown topics only, and never fail the whole review.
        if(!consent||mode!="local"||Commands.Sensitive(doc)||ReviewHints.FocusTopics(doc).Length>0||ReviewHints.IsBenefitChange(doc))return fallback;
        var clean=Clean(doc);
        bool partial=!AiClient.FitsLocalInput(Prompt,new{document=clean});
        if(partial){
            int low=0,high=clean.Length;
            while(low<high){
                int mid=low+(high-low+1)/2;
                if(AiClient.FitsLocalInput(Prompt,new{document=clean[..mid]}))low=mid;else high=mid-1;
            }
            if(low<20)return fallback with{Method="로컬 규칙 · AI 입력 한도"};
            clean=clean[..low];
        }
        report?.Invoke("로컬 AI 문서 목적·핵심 개념 추출");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try{
            var result=FromResponse(clean,await ask(Prompt,new{document=clean},limit.Token));
            // A partial document must not exclude other topics from the full-document review.
            return partial?result with{Method=result.Method+" · 문서 일부",Concepts=Select(fallback.Concepts.Concat(result.Concepts),doc)}:result;
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return fallback with{Method="로컬 규칙 · AI 시간 초과"};}
        catch(InvalidOperationException){return fallback with{Method="로컬 규칙 · AI 미완료"};}
    }
    public static string[][] Focus(string doc,DocumentIntent? intent){
        var known=ReviewHints.FocusTopics(doc);
        return known.Length>0?known:intent==null||intent.Method.Contains("문서 일부",StringComparison.Ordinal)?[]:intent.Topics;
    }
}
