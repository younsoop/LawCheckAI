using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
namespace LawCheckAI;
public record ReviewBoxData(string PlainText,string ClipboardHtml,string ClipboardRtf);
public static class ReviewBox {
    static IEnumerable<(string Heading,string Text)> Sections(Finding f){
        yield return ("검토사항",f.Status.Length==0?"검토 결과":"검토 결과: "+f.Status);
        if(IsLookupFailureNote(f))yield return ("검증 미완료","공식 법령 근거가 확인되지 않았습니다. 아래 내용은 오류 및 추가 확인 사항이며, 법적 적합성을 판단한 결과가 아닙니다.");
        if(IsAiFailureNote(f))yield return ("검증 미완료","공식 원문 조회는 되었으나 AI 검토는 완료되지 않았습니다. 조회한 조문은 관련 후보이며, 적용 적합성은 확인되지 않았습니다. 법적 근거를 확정한 수정 문안은 생성하지 않습니다.");
        if(!string.IsNullOrWhiteSpace(f.Summary))yield return ("검토 의견",f.Summary);
        if(!string.IsNullOrWhiteSpace(f.CheckPoints))yield return ("추가 확인 사항",f.CheckPoints);
        if(f.Sources.Count>0)yield return ("조회한 법령 원문",string.Join("\n",f.Sources.Select(s=>s.Id+" · "+s.Label)));
        if(f.Guidelines is {Count:>0})yield return ("검색한 업무 지침",string.Join("\n",f.GuidelineGroups.Select(g=>"• "+g.DisplayFile+"\n  "+g.ReferenceLine)));
        if(f.Warnings.Count>0)yield return ("주의 사항",string.Join("\n",f.DisplayWarnings));
        if(!string.IsNullOrWhiteSpace(f.ProofreadStatus)||!string.IsNullOrWhiteSpace(f.Proofread))
            yield return ("맞춤법·문장 교정 (검토용)",f.ProofreadStatus+(f.Proofread!=""&&f.Proofread!=f.RecommendedDraft&&!f.RecommendedDraft.EndsWith("\n\n2. "+f.Proofread,StringComparison.Ordinal)?"\n"+f.Proofread:""));
        if(!string.IsNullOrWhiteSpace(f.ProofreadNotes))yield return ("교정 내역 및 권장 표현",f.ProofreadNotes);
        if(!string.IsNullOrWhiteSpace(f.WritingReferences))yield return ("공문 참고자료",f.WritingReferences);
        if(!string.IsNullOrWhiteSpace(f.Rewrite))yield return (f.DraftIsOriginal?"검토용 공문 초안 (원문 유지)":"검토용 수정 문안",f.Rewrite);
        if(!string.IsNullOrWhiteSpace(f.DraftNotice)||!string.IsNullOrWhiteSpace(f.RecommendedDraft))
            yield return (f.DraftIsOriginal?"검토용 공문 초안 (원문 유지)":"추천 공문 문안 (표현 정리)",f.DraftNotice+(f.RecommendedDraft!=""?"\n"+f.RecommendedDraft:""));
        yield return ("","※ 업무 참고용 검토 결과. 실제 법령·지침 및 적용 조건을 확인하세요.");
    }
    static string NormalizeRaw(string s)=>s.Replace("\r\n","\n").Replace('\r','\n').Replace("\t","  ");
    static string Normalize(string s)=>NormalizeRaw(s).Trim();
    static CorrectionRange[] SectionChanges(Finding f,string heading,string text){
        CorrectionRange[] ForSuffix(string body,CorrectionRange[]? changes)=>
            body!=""&&text.EndsWith(body,StringComparison.Ordinal)?CorrectionDiff.Shift(changes,text.Length-body.Length):[];
        if(heading=="맞춤법·문장 교정 (검토용)"&&text==f.ProofreadStatus+"\n"+f.Proofread)return ForSuffix(f.Proofread,f.ProofreadChanges);
        if((heading is "검토용 수정 문안" or "검토용 공문 초안 (원문 유지)") && text==f.Rewrite)return f.RewriteChanges??[];
        if(heading is "추천 공문 문안 (표현 정리)" or "검토용 공문 초안 (원문 유지)")return ForSuffix(f.RecommendedDraft,f.RecommendedChanges);
        return [];
    }
    static IEnumerable<(string Text,bool Changed)> RichSegments(string text,CorrectionRange[]? ranges){
        int leading=text.Length-text.TrimStart().Length;
        string trimmed=text.Trim();
        var adjusted=(ranges??[]).Select(r=>{
            int start=Math.Max(0,r.Start-leading),end=Math.Min(trimmed.Length,r.Start+r.Length-leading);
            return new CorrectionRange(start,end-start);
        }).Where(r=>r.Length>0).ToArray();
        return CorrectionDiff.Segments(trimmed,adjusted);
    }
    public static bool CanCopy(Finding f){
        if(string.IsNullOrWhiteSpace(f.Summary)&&string.IsNullOrWhiteSpace(f.Rewrite)&&f.Sources.Count==0&&f.Guidelines is not {Count:>0})return false;
        var content=string.Join("\n",Sections(f).Select(s=>s.Heading+"\n"+s.Text));
        return content.Length<=30000&&!Commands.Sensitive(content)&&!content.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t'));
    }
    // Verify the actual published clipboard content before sending Ctrl+V.
    public static bool MatchesClipboard(ReviewBoxData expected,string? plain,string? rtf,bool requireRtf)=>
        plain!=null&&plain.TrimEnd('\0').Replace("\r\n","\n")==expected.PlainText.Replace("\r\n","\n")&&
        (!requireRtf||(rtf!=null&&rtf.TrimEnd('\0')==expected.ClipboardRtf));
    public static bool IsLookupFailureNote(Finding f)=>
        (f.Status is "원문 조회 실패" or "후보 없음" or "후보 검색 실패" or "조회 실패")&&
        f.Sources.Count==0&&string.IsNullOrWhiteSpace(f.Rewrite)&&!string.IsNullOrWhiteSpace(f.Summary)&&string.IsNullOrWhiteSpace(f.ManualPrompt);
    public static bool IsAiFailureNote(Finding f)=>
        f.Status=="원문 확인 · AI 검토 실패"&&f.Sources.Count>0&&
        string.IsNullOrWhiteSpace(f.Rewrite)&&string.IsNullOrWhiteSpace(f.ManualPrompt)&&
        !string.IsNullOrWhiteSpace(f.Summary)&&f.Warnings.Any(w=>w.StartsWith("AI 검토:",StringComparison.Ordinal))&&
        !f.Warnings.Any(w=>w.Contains("AI 응답에 검증되지 않은 출처"));
    public static bool IsIncompleteNote(Finding f)=>IsLookupFailureNote(f)||IsAiFailureNote(f);
    public static bool CanInsert(Settings settings,string command,Finding f){
        var c=Commands.Parse(command);
        if(!settings.ExternalAutoReview||settings.ExternalOutput!="insert"||(settings.AiMode is not ("local" or "law"))||c.Scope!="paragraph"||!CanCopy(f))return false;
        // Explicitly labeled failure notes are review observations, not legal grounds or revised wording.
        if(IsIncompleteNote(f))return true;
        if(f.BlockLegalDraft&&f.Rewrite==""&&(f.RecommendedDraft==""||f.DraftBasisIds is {Count:2}&&f.DraftBasisIds.All(id=>f.Sources.Any(s=>s.Id==id)))&&f.ManualPrompt==""&&f.Summary!=""&&f.Status is ("보완 권고" or "판단 유보")&&!f.Warnings.Any(w=>w.Contains("AI 응답에 검증되지 않은 출처")||w.Contains("AI 검토:")))return true;
        // Explicit request for an official wording draft: permit the labeled
        // observation box even when legal review could not start. Never
        // bypass invalid source-ID checks or insert an unchecked legal rewrite.
        if(c.Mode=="공문"&&f.RecommendedDraft!=""&&f.Rewrite==""&&f.ManualPrompt==""&&
            f.Status is ("법령 검토 실패" or "AI 검토 실패" or "판단 유보")&&
            !f.Warnings.Any(w=>w.Contains("AI 응답에 검증되지 않은 출처")))return true;
        // User asked to insert guideline review observations too. Never insert a guideline-derived
        // replacement sentence or external manual prompt; keep the draft clearly a review-only note.
        if(c.Mode is "지침검토" or "법령지침검토")
            return string.IsNullOrWhiteSpace(f.Rewrite)&&string.IsNullOrWhiteSpace(f.ManualPrompt)&&!string.IsNullOrWhiteSpace(f.Summary)&&
                (f.Status.StartsWith("지침 · ",StringComparison.Ordinal)||f.Status is "지침 검색 결과" or "지침 근거 없음" or "판단 유보" or "법령·지침 종합 검토");
        if((c.Mode is "근거" or "공문")&&f.Status=="판단 유보"&&f.Sources.Count==0&&f.Proofread!=""&&
            string.IsNullOrWhiteSpace(f.Rewrite)&&string.IsNullOrWhiteSpace(f.ManualPrompt)&&
            !f.Warnings.Any(w=>w.Contains("AI 응답에 검증되지 않은 출처")||w.Contains("AI 검토:")))return true;
        if(f.Status=="조문 원문 확인"&&f.Sources.Count>0)
            return string.IsNullOrWhiteSpace(f.Rewrite)&&string.IsNullOrWhiteSpace(f.ManualPrompt);
        if(settings.AiMode=="law")
            return string.IsNullOrWhiteSpace(f.Rewrite)&&string.IsNullOrWhiteSpace(f.ManualPrompt)&&!string.IsNullOrWhiteSpace(f.Summary)&&
                (f.Status is "원문 확인" or "조문 원문 확인" or "판단 유보" or "AI 미사용");
        if(f.Status is not ("적합" or "보완 권고" or "부적합" or "판단 유보" or "AI 보조 결과"))return false;
        if(f.Warnings.Any(w=>w.Contains("AI 응답에 검증되지 않은 출처")||w.Contains("AI 검토:")))return false;
        // A review-only box is allowed when a real review was performed, even if no revised wording exists.
        return ExternalReview.CanInsert(settings,command,f)||(!string.IsNullOrWhiteSpace(f.Summary)&&f.Sources.Count>0);
    }
    static int CellWidth(Rune r){
        int n=r.Value;
        var category=Rune.GetUnicodeCategory(r);
        if(category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)return 0;
        return (n>=0x1100&&n<=0x115f)||(n>=0x2e80&&n<=0xa4cf)||(n>=0xac00&&n<=0xd7ff)||(n>=0xf900&&n<=0xfaff)||(n>=0xfe10&&n<=0xfe6f)||(n>=0xff01&&n<=0xff60)||(n>=0x1f300&&n<=0x1faff)?2:1;
    }
    static IEnumerable<string> Wrap(string text,int width){
        foreach(var line in Normalize(text).Split('\n')){
            var b=new StringBuilder();int used=0;
            foreach(var r in line.EnumerateRunes()){
                int n=CellWidth(r);
                if(used+n>width&&b.Length>0){yield return b.ToString()+new string(' ',width-used);b.Clear();used=0;}
                b.Append(r.ToString());used+=n;
            }
            yield return b.ToString()+new string(' ',Math.Max(0,width-used));
        }
    }
    public static string SafeFormat(string? value)=>value is "rtf-mono" or "rtf-color" or "rtf-basic" or "text"?value:"rtf-mono";
    // RTF uses signed UTF-16 code units, with one fallback character for Unicode.
    static string RtfEscape(string value)=>RtfEscapeRaw(value.Trim());
    static string RtfEscapeRaw(string value){
        var b=new StringBuilder();
        foreach(char c in NormalizeRaw(value)){
            if(c=='\n')b.Append(@"\line ");
            else if(c is '\\' or '{' or '}')b.Append('\\').Append(c);
            else if(c>=32&&c<=126)b.Append(c);
            else b.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
        }
        return b.ToString();
    }
    static string RtfRich(string value,CorrectionRange[]? ranges,int red)=>string.Concat(RichSegments(value,ranges).Select(s=>s.Changed?@"{\cf"+red+@"\ul "+RtfEscapeRaw(s.Text)+"}":RtfEscapeRaw(s.Text)));
    static string BasicRtfTable(Finding f,bool leadingNewline){
        var b=new StringBuilder(@"{\rtf1\ansi\ansicpg1252\uc1\deff0{\fonttbl{\f0\fnil\fcharset129 Malgun Gothic;}}");
        if(Sections(f).Any(s=>SectionChanges(f,s.Heading,s.Text).Length>0))b.Append(@"{\colortbl;\red185\green28\blue28;}");
        b.Append(@"\f0\fs20 ");
        if(leadingNewline)b.Append(@"\pard\par ");
        // Explicit four cell borders, not merely HTML/CSS style; one native table cell.
        b.Append(@"\trowd\trgaph108\trleft0\clvertalt\clbrdrt\brdrs\brdrw15\clbrdrl\brdrs\brdrw15\clbrdrb\brdrs\brdrw15\clbrdrr\brdrs\brdrw15\cellx8400\pard\intbl\f0\fs20 ");
        bool first=true;
        foreach(var (heading,text) in Sections(f)){
            if(!first)b.Append(@"\line\line ");
            first=false;
            if(heading!="")b.Append(@"\b ").Append(RtfEscape(heading)).Append(@"\b0\line ");
            b.Append(RtfRich(text,SectionChanges(f,heading,text),1));
        }
        return b.Append(@"\cell\row\pard }").ToString();
    }
    // One native table cell, as in the verified basic format. Styled paragraphs
    // keep the structure simple for HWP and Word RTF importers.
    static string StyledRtfTable(Finding f,bool leadingNewline,EditorStyle style,bool mono,bool keepTogether){
        int bg=style.Background??0xffffff;
        bool dark=EditorStyle.Contrast(0xffffff,bg)>EditorStyle.Contrast(0x000000,bg);
        int fg=style.Foreground??(dark?0xe7edf4:0x273544);
        if(EditorStyle.Contrast(fg,bg)<4.5)fg=dark?0xffffff:0x000000;
        int[] colors=mono?
            [0x111111,0x222222,0xe6e6e6,0x555555,0xb0b0b0,0xf3f3f3,0xfafafa,0x222222,0x222222,0xe6e6e6,0x111111,0xe6e6e6,0x555555,0xffffff,0x888888]:
            dark?
            [0xbddbf5,fg,0x29445b,0x8197a9,0x52687a,0x303c49,0x294c3c,0xcaead4,0xffd597,0x543e20,0xffb5b5,0x532e35,0xc4cbd4,bg,0xb8d3be]:
            [0x173650,fg,0xe8eef5,0x78909c,0xd8e0e7,0xf4f6f8,0xedf6f0,0x244c35,0x8a5300,0xfff0d5,0x9b3535,0xfce8e8,0x536575,bg,0xb8d3be];
        int body=(int)Math.Round(style.BodyPoints*2);
        string face=RtfEscape(style.Face);
        var b=new StringBuilder(@"{\rtf1\ansi\ansicpg1252\uc1\deff0{\fonttbl{\f0\fnil\fcharset129 ").Append(face).Append(@";}}{\colortbl;");
        foreach(int color in colors.Append(!mono&&dark?0xff7777:0xb91c1c))b.Append(FormattableString.Invariant($"\\red{(color>>16)&255}\\green{(color>>8)&255}\\blue{color&255};"));
        b.Append(@"}\f0\fs").Append(body).Append(' ');
        if(leadingNewline)b.Append(@"\pard\par ");
        // 170 twips ≈ 3 mm. Keep short/medium boxes together when the
        // importer supports nonbreaking rows; long reports can span pages.
        // Auto width still requests 100%, with a 170 mm cell fallback.
        b.Append(@"\trowd\trgaph170\trleft0")
         .Append(keepTogether&&Sections(f).Sum(s=>s.Heading.Length+s.Text.Length)<=2200?@"\trkeep":"")
         .Append(style.HasWidth?@"\trftsWidth3\trwWidth"+style.Width:@"\trftsWidth2\trwWidth5000")
         .Append(@"\clvertalt\clbrdrt\brdrs\brdrw15\brdrcf4\clbrdrl\brdrs\brdrw15\brdrcf4\clbrdrb\brdrs\brdrw15\brdrcf4\clbrdrr\brdrs\brdrw15\brdrcf4")
         .Append(@"\clpadl170\clpadfl3\clpadr170\clpadfr3\clpadt170\clpadft3\clpadb170\clpadfb3\clcbpat14")
         .Append(style.HasWidth?@"\clftsWidth3\clwWidth"+style.Width:@"\clftsWidth2\clwWidth5000")
         .Append(@"\cellx").Append(style.Width);
        bool first=true;
        void Paragraph(string value,int fs,int cf,int background=0,bool bold=false,int before=0,int after=100,bool divider=false,bool indent=false,bool keepNext=false,CorrectionRange[]? changes=null){
            if(!first)b.Append(@"\par ");
            first=false;
            b.Append(@"\pard\intbl\plain\f0\fs").Append(fs)
             .Append(@"\cf").Append(cf)
             .Append(@"\sl336\slmult1\sb").Append(before).Append(@"\sa").Append(after);
            if(indent)b.Append(@"\li100\ri100");
            if(keepNext)b.Append(@"\keepn");
            if(divider)b.Append(@"\brdrt\brdrs\brdrw8\brdrcf5\brsp70");
            if(background!=0)b.Append(@"\shading10000\cfpat").Append(background).Append(@"\cbpat").Append(background);
            if(bold)b.Append(@"\b");
            b.Append(' ').Append(RtfRich(value,changes,16));
        }
        Paragraph("법령·지침 검토사항",body+5,1,3,true,60,80,keepNext:true);
        int sc=9,sbg=10;
        if(f.Status=="적합"){sc=8;sbg=7;}
        else if(f.Status=="부적합"||IsLookupFailureNote(f)){sc=11;sbg=12;}
        Paragraph(f.Status.Length==0?"검토 결과":"검토 결과: "+f.Status,body,sc,sbg,true,0,70,true,true,true);
        Paragraph("LawCheck AI · 업무 검토용",Math.Max(16,body-2),13,0,false,0,80);
        foreach(var (heading,text) in Sections(f).Skip(1)){
            if(heading==""){Paragraph(text,Math.Max(16,body-2),13,0,false,80,40,true);continue;}
            Paragraph("■ "+heading,body+2,1,0,true,100,50,true,false,true);
            int sectionBg=heading switch{"조회한 법령 원문" or "검색한 업무 지침"=>6,"검토용 수정 문안" or "추천 공문 문안 (표현 정리)" or "검토용 공문 초안 (원문 유지)"=>7,"주의 사항" or "검증 미완료"=>10,_=>0};
            int sectionFg=sectionBg==7?8:sectionBg==10?9:2;
            // Ensure custom source foreground remains legible on colored panels.
            if(sectionBg!=0&&EditorStyle.Contrast(colors[sectionFg-1],colors[sectionBg-1])<4.5) sectionFg=1;
            Paragraph(text,body,sectionFg,sectionBg,false,20,85,false,sectionBg!=0,changes:SectionChanges(f,heading,text));
        }
        return b.Append(@"\cell\row\pard }").ToString();
    }
    static string Encode(string value)=>WebUtility.HtmlEncode(Normalize(value)).Replace("\n","<br>");
    static string EncodeRich(string value,CorrectionRange[] changes,string red)=>string.Concat(RichSegments(value,changes).Select(s=>{
        string encoded=WebUtility.HtmlEncode(NormalizeRaw(s.Text)).Replace("\n","<br>");
        return s.Changed?"<span style='color:"+red+";text-decoration:underline'>"+encoded+"</span>":encoded;
    }));
    public static ReviewBoxData Create(Finding f,bool leadingNewline,EditorStyle? style=null,bool basic=false,bool mono=true,bool keepTogether=true){
        if(!CanCopy(f))throw new InvalidOperationException("검토사항이 비어 있거나 민감정보·길이 제한으로 박스를 복사할 수 없습니다.");
        const int width=46;
        var plain=new StringBuilder();
        if(leadingNewline)plain.Append("\r\n");
        plain.Append('┌').Append('─',width+2).Append("┐\r\n");
        var fragment=new StringBuilder();
        if(leadingNewline)fragment.Append("<p style='margin:0'><br></p>");
        var st=style??EditorStyle.Empty;
        string fs=st.BodyPoints.ToString("0.##",CultureInfo.InvariantCulture);
        string border=mono?"#555555":"#78909c",header=basic?"#ffffff":mono?"#e6e6e6":"#e8eef5",headingColor=mono?"#111111":"#173650",bodyBackground=mono?"#ffffff":$"#{st.Background??0xffffff:x6}";
        int bodyColor=mono?0x222222:st.Foreground??0x273544;
        if(!mono&&EditorStyle.Contrast(bodyColor,st.Background??0xffffff)<4.5)bodyColor=EditorStyle.Contrast(0,st.Background??0xffffff)>4.5?0:0xffffff;
        fragment.Append("<table xmlns:x='urn:schemas-microsoft-com:office:excel' border='1' cellspacing='0' cellpadding='8' style='border:1pt solid ").Append(border).Append(";border-collapse:collapse;width:100%;font-family:").Append(WebUtility.HtmlEncode(st.Face)).Append(",sans-serif;font-size:").Append(fs).Append("pt;'>");
        bool first=true;
        foreach(var (heading,text) in Sections(f)){
            if(!first){plain.Append("│ ").Append(' ',width).Append(" │\r\n");}
            first=false;
            if(heading!=""){
                foreach(var line in Wrap("["+heading+"]",width))plain.Append("│ ").Append(line).Append(" │\r\n");
                fragment.Append("<tr><td x:str style='background-color:").Append(header).Append(";color:").Append(headingColor).Append(";font-weight:bold;border:1pt solid ").Append(border).Append(";mso-number-format:\\@;'>").Append(Encode(heading)).Append("</td></tr>");
            }
            foreach(var line in Wrap(text,width))plain.Append("│ ").Append(line).Append(" │\r\n");
            bool rewrite=heading is "검토용 수정 문안" or "추천 공문 문안 (표현 정리)" or "검토용 공문 초안 (원문 유지)";
            string cellBg=basic?"#ffffff":rewrite?(mono?"#fafafa":"#edf6f0"):bodyBackground;
            string cellFg=rewrite?(mono?"#222222":"#244c35"):$"#{bodyColor:x6}";
            fragment.Append("<tr><td x:str style='white-space:normal;vertical-align:top;border:1pt solid ").Append(border).Append(";background-color:").Append(cellBg).Append(";color:").Append(cellFg).Append(";mso-wrap-style:wrap;mso-number-format:\\@;'>").Append(EncodeRich(text,SectionChanges(f,heading,text),!basic&&!mono&&!rewrite&&EditorStyle.Contrast(0xffffff,st.Background??0xffffff)>EditorStyle.Contrast(0,st.Background??0xffffff)?"#ff7777":"#b91c1c")).Append("</td></tr>");
        }
        plain.Append('└').Append('─',width+2).Append("┘");
        fragment.Append("</table>");
        return new(plain.ToString(),CfHtml(fragment.ToString()),basic?BasicRtfTable(f,leadingNewline):StyledRtfTable(f,leadingNewline,style??EditorStyle.Empty,mono,keepTogether));
    }
    // Windows CF_HTML offsets count UTF-8 bytes, not UTF-16 characters.
    static string CfHtml(string fragment){
        const string before="<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
        const string after="<!--EndFragment--></body></html>";
        static string Header(int a,int b,int c,int d)=>FormattableString.Invariant($"Version:1.0\r\nStartHTML:{a:D10}\r\nEndHTML:{b:D10}\r\nStartFragment:{c:D10}\r\nEndFragment:{d:D10}\r\n");
        int start=Encoding.UTF8.GetByteCount(Header(0,0,0,0));
        int fragStart=start+Encoding.UTF8.GetByteCount(before);
        int fragEnd=fragStart+Encoding.UTF8.GetByteCount(fragment);
        int end=fragEnd+Encoding.UTF8.GetByteCount(after);
        return Header(start,end,fragStart,fragEnd)+before+fragment+after;
    }
}
