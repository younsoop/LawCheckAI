using LawCheckAI;
public static class CorrectionDiffTests {
    static void Assert(bool condition,string name){if(!condition)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
    static string Changed(string before,string after)=>string.Concat(CorrectionDiff.Segments(after,CorrectionDiff.Compare(before,after)).Where(s=>s.Changed).Select(s=>s.Text));
    public static void Run(){
        Assert(Changed("문장 그대로","문장 그대로")=="","unchanged text not highlighted");
        Assert(Changed("급여가 확인","급여를 확인")=="를","only corrected glyph");
        Assert(Changed("가나다라마바사","가나타라마하사")=="타하","separated corrections");
        Assert(Changed("자료를확인","자료를 확인").Contains('확'),"visible spacing correction");
        Assert(Changed("자료를를 확인","자료를 확인").Length>0,"visible deletion marker");
        Assert(Changed("😀 확인","😃 확인")=="😃","surrogate pair not split");
        string original="급여가 확인",body="급여를 확인";
        string draft="1. 관련 근거\n  가. 예시\n\n2. "+body;
        var ranges=CorrectionDiff.Compare(original,body);
        var f=new Finding("판단 유보","검토 의견","",[],[],Proofread:body,RecommendedDraft:draft,ProofreadChanges:ranges,RecommendedChanges:CorrectionDiff.ForDraft(draft,body,ranges));
        var segments=CorrectionDiff.Segments(draft,f.RecommendedChanges).ToArray();
        Assert(string.Concat(segments.Select(s=>s.Text))==draft&&segments.Single(s=>s.Changed).Text=="를","draft preserves legal heading and marks body only");
        foreach(bool basic in new[]{false,true}){
            var box=ReviewBox.Create(f,false,basic:basic);
            Assert(box.ClipboardHtml.Contains("color:#b91c1c;text-decoration:underline")&&box.ClipboardRtf.Contains(@"\red185\green28\blue28;")&&box.ClipboardRtf.Contains(basic?@"\cf1\ul ":@"\cf16\ul "),"rich correction box "+basic);
            Assert(!box.PlainText.Contains("color:")&&!box.PlainText.Contains(@"\cf"),"plain text no markup "+basic);
        }
    }
}
