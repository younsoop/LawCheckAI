using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
namespace LawCheckAI;

// Reviewed search hints, not a final legal conclusion. Runtime retrieval is mandatory.
public static class ReviewHints {
    public const string Basic="국민기초생활 보장법";
    public const string Social="사회보장급여의 이용ㆍ제공 및 수급권자 발굴에 관한 법률";
    // Public vocabulary only: infer a search scope, not a person's eligibility.
    public static bool HasAny(string normalized,params string[] terms)=>terms.Any(normalized.Contains);
    // Topic groups are independent of the program name and of a cited statute's title.
    // A known specific topic must occur in the retrieved text, not just its filename or label.
    static readonly string[][] SpecificTopics=[
        ["교정시설","교도소","구치소","수용자","수용기간","수용여부","형집행","형의집행"],
        ["해외체류","국외체류","외국체류","외국에체류","국외에체류","해외에체류","출국기간","해외출국"],
        ["부양의무자","부양능력","부양비","부양거부","부양기피","부양곤란","부양의무","부양받을수없는"],
        ["자활사업","자활근로","조건부수급자","조건부수급","조건불이행"],
        ["위반건축물","불법건축물","불법건축","위반건축","무허가건축","무신고건축","불법증축","무단증축"],
        ["원상회복","원상복구","원상복원","시정명령","시정조치","철거","해체"],
        ["소득인정액","소득평가액","재산의소득환산액"],
        ["가구원변동","가구구성","가구원수","가구원변경","보장가구"],
        ["장애정도","장애등급","장애인등록"],
        ["임차급여","임차료","기준임대료"],
        ["산재보험","산업재해보상보험","산재급여","보험급여원부","산재보상","산업재해보상"]
    ];
    public static string[][] FocusTopics(string doc){
        var n=Commands.Normalize(doc);
        foreach(var c in Commands.ExtractCitations(doc))
            n=n.Replace(Commands.Normalize(c.Name),"",StringComparison.Ordinal);
        var matched=SpecificTopics.Where(group=>group.Any(t=>n.Contains(t,StringComparison.Ordinal))).ToArray();
        // In a data request, the specific record being requested is the topic.
        // General income/household concepts must not admit unrelated evidence.
        if(IsDataInquiry(doc)&&matched.Any(g=>g[0]=="산재보험"))
            return matched.Where(g=>g[0] is not ("소득인정액" or "가구원변동")).ToArray();
        return matched;
    }
    public static bool TopicMatches(string text,string[][] topics,bool legal=false){
        if(topics.Length==0)return true;
        var n=Commands.Normalize(text);
        return topics.Any(g=>g.Any(t=>n.Contains(t,StringComparison.Ordinal))||
            (legal&&g[0]=="교정시설"&&n.Contains("교정")&&HasAny(n,"자료","전산망","협조")));
    }
    public static string TopicSummary(string doc)=>string.Join(", ",FocusTopics(doc).Select(g=>g[0]));
    public static bool IsDataInquiry(string doc){
        var n=Commands.Normalize(Commands.WithoutCitations(doc));
        if(HasAny(n,"결정하고자","결정합니다","처분합니다","환수하고자","지급하고자","정산하고자","중지하고자"))return false;
        return HasAny(n,"확인의뢰","확인요청","조회요청","조회의뢰","자료제공요청","자료를요청","자료를의뢰","자료요청","자료제출요청","제출하여주시","원부를의뢰","원부를요청")||
            (HasAny(n,"회신하여주시","회신바라","회신을요청","회신해주시")&&HasAny(n,"확인하고자","확인하기위하","확인여부","수용여부","지급내역","상세내역","자료","원부","조회"));
    }
    public static bool IsBenefitChange(string doc){
        var n=Commands.Normalize(doc);
        return !IsDataInquiry(doc)&&HasAny(n,"급여","연금","양육비","수당")&&HasAny(n,"변동","변경","증액","감액","환수","반환","과오지급","소급","중지","정지");
    }
    public static bool IsChangeNotice(string doc){
        var n=Commands.Normalize(doc);
        return IsBenefitChange(doc)&&HasAny(n,"알려드리","통보","업무에참고","업무협조","붙임")&&!HasAny(n,"결정하고자","결정합니다","처분합니다","명령합니다");
    }
    public static string Purpose(string doc){
        var n=Commands.Normalize(doc);
        if(IsDataInquiry(doc))return "자료 확인·업무 협조";
        if(IsChangeNotice(doc))return "기존 급여의 변동사항을 반영한 지급업무 통보·협조";
        if(IsBenefitChange(doc))return "급여 변경·지급 정산";
        if(HasAny(n,"자료요청","자료를","회신","협조요청"))return "자료 확인·업무 협조";
        if(HasAny(n,"결정하고자","결정합니다","책정"))return "급여·행정 결정";
        if(HasAny(n,"보고","검토결과"))return "보고·검토";
        return "문서 내용 확인";
    }
    public static string BenefitCheckPoints(string doc){
        if(!IsBenefitChange(doc))return "";
        return "사업별 확인 사항 (가능한 변동 요인으로, 실제 발생 사실을 의미하지 않음): 소득·재산 및 소득인정액, 가구·가족 구성, 연령과 수급 자격, 장애 관련 요건, 지급 오류·소급 적용 여부. 해당 사업의 기준과 변동일·적용월·과소/과다 지급액, 환수 요건 및 통지 절차를 확인하세요. 붙임 내용 및 개별 대상자의 실제 변동 사유는 별도 확인이 필요합니다.";
    }
    public static string ContextSummary(string doc){
        if(IsDataInquiry(doc))return "문서 목적: 자료 확인·업무 협조\n자료 요청의 대상, 목적, 요청 권한 및 필요한 범위를 확인합니다. 급여의 변경·정산 사실은 추정하지 않습니다.";
        if(!IsBenefitChange(doc))return "";
        var month=Regex.Match(doc,@"(?<y>20\d{2})\s*년\s*(?<m>1[0-2]|[1-9])\s*월");
        return "문서 목적: "+Purpose(doc)+(month.Success?" · 업무 시점 "+month.Groups["y"].Value+"년 "+month.Groups["m"].Value+"월 (법령 검색어가 아닌 적용시점 확인 대상)":"")+
            "\n"+(IsChangeNotice(doc)?"대상자 통보 문단이며, 개별 급여의 결정·환수 적법성까지 확정하는 문서로 보지 않습니다.":"급여 변경 또는 정산의 실제 사유와 요건을 사업별로 확인해야 합니다.");
    }
    public static string NoticeWording(string body){
        if(!IsChangeNotice(body)||Commands.ExtractCitations(body).Count>0||Commands.HasUnresolvedCitation(body))return "";
        // Meaning-preserving edits only; never turn possible change factors into facts.
        return body.Trim().Replace("지급함에 있어","지급과 관련하여",StringComparison.Ordinal)
            .Replace("급여지급 업무","급여 지급 업무",StringComparison.Ordinal);
    }
    public static bool IsCorrectionInquiry(string doc) {
        var n=Commands.Normalize(doc);
        return n.Contains("국민기초생활보장")&&n.Contains("수급")&&
            new[]{"교정시설","교도소","구치소"}.Any(n.Contains)&&
            new[]{"수용","입소","출소"}.Any(n.Contains)&&
            new[]{"자료","조회","확인","협조"}.Any(n.Contains);
    }
    public static bool IsBuildingInquiry(string doc){
        var n=Commands.Normalize(doc);
        return new[]{"불법건축","위반건축물","무허가건축","무신고건축","불법증축","무단증축","무단용도변경"}.Any(n.Contains);
    }
    public static bool IsLivelihoodAmountInquiry(string doc){
        var n=Commands.Normalize(doc);
        return n.Contains("생계급여")&&n.Contains("소득인정액")&&
            (n.Contains("선정기준")||n.Contains("지급액")||n.Contains("급여액"));
    }
    public static bool IsSurveyNoticeNotPayment(Evidence e){
        var c=Commands.Cite(e.Label);
        if(c==null||Commands.Normalize(c.Name)!=Commands.Normalize(Basic)||c.Article!="25조")return false;
        var n=Commands.Normalize(e.Text);
        return n.Contains("조사")&&n.Contains("통보")&&!n.Contains("생계급여")&&!n.Contains("급여액");
    }
    public static List<Evidence> LivelihoodBasis(string doc,IEnumerable<Evidence> sources){
        if(!IsLivelihoodAmountInquiry(doc))return [];
        var valid=sources.Where(e=>LawDiscovery.Current(new LawHit(Basic,"","eflaw",e.Effective,"",""))).ToList();
        Evidence? Find(string paragraph,params string[] terms)=>valid.FirstOrDefault(e=>
            Commands.Normalize(e.Label)==Commands.Normalize(new Citation(Basic,"8조",paragraph).Label)&&terms.All(t=>Commands.Normalize(e.Text).Contains(t)));
        var a=Find("2","생계급여","소득인정액","선정기준");
        var b=Find("3","생계급여","소득인정액","선정기준","최저보장수준");
        return a==null||b==null?[]:LawOrder.Evidence([a,b]);
    }
    // Only the narrowly recognized, single leading erroneous citation may be removed.
    // Any other citation, uncertain scope or missing official paragraph blocks the legal draft.
    public static string ReplaceSurveyCitationDraft(string body,IEnumerable<Evidence> sources,out List<Evidence> basis){
        basis=[];
        var refs=Commands.ExtractCitations(body);
        if(refs.Count!=1||Commands.HasUnresolvedCitation(body)||!IsLivelihoodAmountInquiry(body)||
            Commands.Normalize(refs[0].Name)!=Commands.Normalize(Basic)||refs[0].Article!="25조"||
            !sources.Any(e=>IsSurveyNoticeNotPayment(e)&&LawDiscovery.Current(new LawHit(Basic,"","eflaw",e.Effective,"",""))))return "";
        var m=Regex.Match(body.Trim(),@"^「?국민기초생활\s*보장법」?\s*제?\s*25\s*조(?:\s*제?\s*2\s*항)?\s*에\s*따라\s+");
        if(!m.Success||refs[0].Paragraph is not ("" or "2")||refs[0].Item!=""||refs[0].Subitem!="")return "";
        var remaining=body.Trim()[m.Length..];
        if(remaining.Length==0||Commands.ExtractCitations(remaining).Count>0||Commands.HasUnresolvedCitation(remaining))return "";
        basis=LivelihoodBasis(body,sources);
        if(basis.Count!=2)return "";
        return "1. 관련 근거\n"+LawOrder.RelatedLines(basis)+"\n\n2. "+remaining;
    }
    public static string ReplaceCorrectionCitationDraft(string body,IEnumerable<Evidence> evidence,out List<Evidence> basis){
        basis=[];
        var refs=Commands.ExtractCitations(body);
        if(!IsCorrectionInquiry(body)||refs.Count!=1||Commands.HasUnresolvedCitation(body)||
            Commands.Normalize(refs[0].Name)!=Commands.Normalize(Social)||refs[0].Article!="19조"||
            refs[0].Paragraph is not ("" or "1" or "2")||refs[0].Item!=""||refs[0].Subitem!="")return "";
        var current=evidence.Where(e=>LawDiscovery.Current(new LawHit(Basic,"","eflaw",e.Effective,"",""))).ToList();
        var pair=ConditionalSources(body,current);
        if(pair.Count!=2)return "";
        // Remove only the exact, recognized citation phrase; retain all remaining facts.
        var pattern=@"「사회보장급여의\s*이용[·ㆍ・]제공\s*및\s*수급권자\s*발굴에\s*관한\s*법률」\s*제\s*19\s*조(?:\s*제?\s*[12]\s*항)?\s*에\s*(?:의거하여|의거|따라)\s*[,，]?\s*";
        var matches=Regex.Matches(body,pattern);
        if(matches.Count!=1)return "";
        var remaining=Regex.Replace(body,pattern," ").Trim();
        if(Commands.ExtractCitations(remaining).Count>0||Commands.HasUnresolvedCitation(remaining))return "";
        remaining=remaining.Replace("수용 여부를 확인 의뢰하오니","수용 여부를 확인하고자 자료를 요청하오니",StringComparison.Ordinal);
        basis=pair;
        return "※ 보장기관의 확인조사 및 자료 요청 권한·범위를 확인한 경우에만 사용하세요.\n\n1. 관련 근거 (적용 여부 확인 필요)\n"+LawOrder.RelatedLines(basis)+"\n\n2. "+remaining;
    }
    // An existing-recipient investigation and the data-cooperation procedure are
    // separate legal elements. A matching keyword alone is not a verified chain.
    static readonly string[][] SocialRequestRecords=[
        ["산업재해보상보험","산재보험","산재급여","보험급여원부"],
        ["건강보험","건강보험자격","건강보험료"],
        ["고용보험","고용보험자격","고용보험료"],
        ["국민연금","국민연금원부","국민연금가입"]
    ];
    static string[][] RequestedSocialRecords(string doc){
        var n=Commands.Normalize(Commands.WithoutCitations(doc));
        return SocialRequestRecords.Where(g=>g.Any(n.Contains)).ToArray();
    }
    public static bool IsSocialDataInquiry(string doc){
        var n=Commands.Normalize(Commands.WithoutCitations(doc));
        return !IsCorrectionInquiry(doc)&&IsDataInquiry(doc)&&n.Contains("수급자")&&
            HasAny(n,"급여의적정성","급여적정성","소득변동","소득인정액","확인조사")&&
            HasAny(n,"내역","원부","자료","정보","조회")&&RequestedSocialRecords(doc).Length>0;
    }
    public static List<Evidence> SocialInquiryBasis(string doc,IEnumerable<Evidence> sources){
        if(!IsSocialDataInquiry(doc))return [];
        var current=sources.Where(e=>LawDiscovery.Current(new LawHit(Social,"","eflaw",e.Effective,"",""))).ToArray();
        Evidence? Find(Citation c,Func<string,bool> test)=>current.FirstOrDefault(e=>
            Commands.Normalize(e.Label)==Commands.Normalize(c.Label)&&test(Commands.Normalize(e.Text)));
        var records=RequestedSocialRecords(doc);
        var cooperation=Find(new(Social,"7조","4"),n=>n.Contains("보장기관의장")&&n.Contains("자료")&&
            n.Contains("협조를요청")&&records.All(g=>n.Contains(g[0],StringComparison.Ordinal)));
        var investigation=Find(new(Social,"19조"),n=>n.Contains("수급자에대한사회보장급여의적정성")&&
            n.Contains("제7조제1항")&&n.Contains("조사할수있다")&&
            n.Contains("제7조제2항부터제5항까지")&&n.Contains("준용"));
        return cooperation==null||investigation==null?[]:LawOrder.Evidence([cooperation,investigation]);
    }
    // Keep the document body distinct from legal citations. A single recognized
    // leading citation may be moved to the numbered grounds list; never drop others.
    static string SocialInquiryBody(string doc){
        if(!IsSocialDataInquiry(doc)||Commands.HasUnresolvedCitation(doc))return "";
        string remaining=doc.Trim();
        var refs=Commands.ExtractCitations(doc);
        if(refs.Count>0){
            if(refs.Count!=1||Commands.Normalize(refs[0].Name)!=Commands.Normalize(Social)||
                !((refs[0].Article=="7조"&&refs[0].Paragraph=="4")||(refs[0].Article=="19조"&&refs[0].Paragraph is "" or "1" or "2"))||
                refs[0].Item!=""||refs[0].Subitem!="")return "";
            var prefix=Regex.Match(remaining,@"^「사회보장급여의\s*이용[·ㆍ・]제공\s*및\s*수급권자\s*발굴에\s*관한\s*법률」\s*제\s*(?:7\s*조\s*제?\s*4\s*항|19\s*조(?:\s*제?\s*[12]\s*항)?)\s*에\s*(?:의거하여|의거|따라)\s*[,，]?\s*");
            if(!prefix.Success)return "";
            remaining=remaining[prefix.Length..].Trim();
        }
        if(remaining.Length==0||Commands.ExtractCitations(remaining).Count>0||Commands.HasUnresolvedCitation(remaining))return "";
        // Narrow meaning-preserving rewrite for repetitive requests for a named
        // record. Preserve the requested program, remaining details and deadline.
        var revised=Regex.Replace(remaining,
            @"(?<program>주거급여|생계급여|의료급여|교육급여)\s*수급자\s*중\s*소득\s*변동\s*및\s*급여의\s*적정성을\s*확인하고자\s*산재보험\s*(?:급여\s*)?지급\s*상세\s*내역을\s*확인하고자\s*보험급여원부를\s*의뢰하오니",
            "${program} 수급자의 소득 변동 여부 및 급여의 적정성을 확인하기 위하여 산재보험 급여 지급 상세 내역(보험급여원부)을 요청하오니");
        revised=Regex.Replace(revised,@"(?<!\d)(?:\*\*)?(\d{4})\.\s*(\d{1,2})\.\s*(\d{1,2})\.\s*(\([월화수목금토일]\))(?:까지)?(?:\*\*)?",
            m=>$"{m.Groups[1].Value}. {m.Groups[2].Value}. {m.Groups[3].Value}.{m.Groups[4].Value}"+(m.Value.Contains("까지")?"까지":""));
        revised=Proofreading.Apply(revised,"").Text;
        return Reviewer.SafeProofread(remaining,revised);
    }
    public static string SocialInquiryDraft(string doc,IEnumerable<Evidence> sources,out List<Evidence> basis){
        basis=[];
        var remaining=SocialInquiryBody(doc);
        if(remaining=="")return "";
        var verified=SocialInquiryBasis(doc,sources);
        if(verified.Count!=2)return "";
        basis=verified;
        var lines=string.Join("\n",basis.Select((e,i)=>"   "+"가나"[i]+". "+e.Label.Replace('ㆍ','·')));
        return "1. 관련 근거\n"+lines+"\n\n2. 위 관련 근거에 따라 "+remaining;
    }
    public static string SocialInquiryWordingOnly(string doc){
        var remaining=SocialInquiryBody(doc);
        return remaining==""?"":"1. 관련 근거 (적용 여부 확인 필요)\n   (미확인 — 확인 후 기재)\n\n2. "+remaining;
    }
    public static List<Citation> Candidates(string doc){
        var refs=new List<Citation>();
        // Reviewed candidate provisions for the specific livelihood-payment context.
        // Every exact paragraph must still be verified through the current official API.
        if(IsLivelihoodAmountInquiry(doc))
            refs.AddRange([new(Basic,"8조","2"),new(Basic,"8조","3")]);
        if(IsSocialDataInquiry(doc))refs.AddRange([new(Social,"7조","4"),new(Social,"19조")]);
        if(IsCorrectionInquiry(doc))refs.AddRange([new(Basic,"23조","2"),new(Basic,"22조","4"),new(Social,"19조","2"),new(Social,"7조","4")]);
        if(IsBuildingInquiry(doc))refs.AddRange([new("건축법","79조"),new("건축법","80조"),new("건축법","11조"),new("건축법","14조")]);
        var n=Commands.Normalize(doc);
        if(new[]{"개발행위허가","무단형질변경","불법성토","불법절토"}.Any(n.Contains))refs.Add(new("국토의 계획 및 이용에 관한 법률","133조"));
        return refs;
    }
    public static string CheckPoints(string doc){
        var points=new List<string>();
        if(IsSocialDataInquiry(doc))points.Add("• 기존 수급자의 급여 적정성 확인조사인지, 보장기관의 요청 권한 및 자료 제공 범위를 확인하세요.\n• 확인 목적에 필요한 최소 항목·기간만 요청하고 안전한 회신 방법을 사용하세요.");
        if(IsCorrectionInquiry(doc))points.Add("• 조사 목적: 기존 수급자의 급여 적정성 확인인지 확인하세요.\n• 요청 권한: 보장기관 및 관계 기관의 법적 권한, 자료 이용 절차를 확인하세요.\n• 요청 범위: 수용 여부·수용기간 등 필요한 최소 자료만 요청하세요.\n• 보안: 개인정보의 처리·전송 및 회신 방식은 관련 기준에 따르세요.");
        if(IsBuildingInquiry(doc))points.Add("• 위반 유형: 허가·신고 누락, 증축, 용도변경 여부와 허가 서류를 확인하세요.\n• 시정 조치: 관할 허가권자, 시정명령 요건·기간 및 이행강제금 요건을 확인하세요.\n• 별도 규제: 개발행위가 수반되었는지, 관할 조례와 관련 법령의 적용 조건을 확인하세요.");
        return string.Join("\n",points);
    }
    public static List<Evidence> ConditionalSources(string doc,IEnumerable<Evidence> evidence) {
        if(!IsCorrectionInquiry(doc))return [];
        var e=evidence.ToList();
        var a=e.FirstOrDefault(x=>Commands.Normalize(x.Label)==Commands.Normalize(new Citation(Basic,"23조","2").Label)
            &&x.Text.Contains("제22조")&&x.Text.Contains("준용"));
        var b=e.FirstOrDefault(x=>Commands.Normalize(x.Label)==Commands.Normalize(new Citation(Basic,"22조","4").Label)
            &&x.Text.Contains("교정")&&x.Text.Contains("협조"));
        return a==null||b==null?[]:LawOrder.Evidence([a,b]);
    }
    public static string ConditionalDraft(string doc,IEnumerable<Evidence> evidence) {
        var sources=ConditionalSources(doc,evidence);
        if(sources.Count==0)return "";
        // Conditional reference-only draft; never implies authorisation or actual eligibility.
        return "※ 보장기관의 확인조사에 해당하고 자료 요청 권한·범위가 확인된 경우에만 사용할 문안입니다.\n\n"+
            "1. 관련 근거\n"+LawOrder.RelatedLines(sources)+
            "\n\n2. "+doc.Trim();
    }
}
