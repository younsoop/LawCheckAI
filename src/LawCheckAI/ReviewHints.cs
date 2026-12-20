using System;
using System.Collections.Generic;
using System.Linq;
namespace LawCheckAI;

// Reviewed search hints, not a final legal conclusion. Runtime retrieval is mandatory.
public static class ReviewHints {
    public const string Basic="국민기초생활 보장법";
    public const string Social="사회보장급여의 이용ㆍ제공 및 수급권자 발굴에 관한 법률";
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
    public static List<Citation> Candidates(string doc){
        var refs=new List<Citation>();
        // Reviewed candidate provisions for the specific livelihood-payment context.
        // Every exact paragraph must still be verified through the current official API.
        if(IsLivelihoodAmountInquiry(doc))
            refs.AddRange([new(Basic,"8조","2"),new(Basic,"8조","3")]);
        if(IsCorrectionInquiry(doc))refs.AddRange([new(Basic,"23조","2"),new(Basic,"22조","4"),new(Social,"19조","2"),new(Social,"7조","4")]);
        if(IsBuildingInquiry(doc))refs.AddRange([new("건축법","79조"),new("건축법","80조"),new("건축법","11조"),new("건축법","14조")]);
        var n=Commands.Normalize(doc);
        if(new[]{"개발행위허가","무단형질변경","불법성토","불법절토"}.Any(n.Contains))refs.Add(new("국토의 계획 및 이용에 관한 법률","133조"));
        return refs;
    }
    public static string CheckPoints(string doc){
        var points=new List<string>();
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
