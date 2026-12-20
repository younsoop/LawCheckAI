using LawCheckAI;
using System.Xml.Linq;
void Assert(bool yes,string name){if(!yes)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
Assert(Commands.Parse("쳇_").Scope=="paragraph","paragraph");
Assert(Commands.Parse("쳇전문_").Scope=="document","whole document");
Assert(Commands.Parse("쳇_전체검증").Scope=="document","autocomplete alias");
var c=Commands.Cite("국민기초생활보장법 제8조3항")!;
Assert(c.Name=="국민기초생활보장법"&&c.Article=="8조"&&c.Paragraph=="3","citation");
Assert(Commands.ArticleCode("8조의2")=="000802","branch article");
Assert(Commands.Cite("급여 지급액을 결정하고자 합니다.")==null,"plain text");
Assert(Commands.Sensitive("123456-1234567"),"sensitive guard synthetic");
var xml=XDocument.Parse("<법령><조문><조문단위><조문번호>8</조문번호><조문내용>제8조(예제)</조문내용><항><항번호>③</항번호><항내용>가상 조문</항내용></항></조문단위></조문></법령>");
var hit=new LawHit("가상법","1","eflaw","20200101","","");
Assert(LawApi.ParseArticles(xml,hit,new Citation("가상법","8조","3")).Single().Text=="가상 조문","exact paragraph");
try{LawApi.ParseArticles(xml,hit,new Citation("가상법","8조","2"));throw new Exception("unexpected success");}catch(InvalidOperationException){Console.WriteLine("PASS missing paragraph");}
var ordin=XDocument.Parse("<LawService><조문><조><조문번호>8</조문번호><조내용>제8조(예제) 가상 원문</조내용></조></조문></LawService>");
Assert(LawApi.ParseArticles(ordin,new("가상 조례","1","ordin","20200101","전주시",""),new("가상 조례","8조")).Count==1,"ordin body");
Console.WriteLine("Core unit tests passed.");

Assert(new Settings().AiMode=="local","new and migrated default is free local");
Assert(Settings.SafeMode("unknown")=="local"&&Settings.SafeMode("openai")=="openai","no paid fallback");
Assert(AiClient.IsLocalModelName("qwen2.5:7b")&&!AiClient.IsLocalModelName("gpt-oss:120b-cloud")&&!AiClient.IsLocalModelName("https://server/model"),"local model guard");
Assert(Commands.ExtractCitations("「사회보장급여의 이용·제공 및 수급권자 발굴에 관한 법률」 제19조에 의거").Single().Article=="19조","extract explicit document citation");
Assert(Commands.ExtractCitations("법령 관련 문서").Count==0,"do not guess citations offline");
Assert(AiClient.ErrorMessage(429,"{\"error\":{\"code\":\"insufficient_quota\"}}",false).Contains("크레딧"),"quota diagnostic");
Assert(AiClient.ErrorMessage(429,"{\"error\":{\"code\":\"rate_limit_exceeded\"}}",false).Contains("속도"),"rate diagnostic");
var lawResult=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇_","일반 검토 문장",false,CancellationToken.None);
Assert(lawResult.Status=="판단 유보"&&lawResult.ManualPrompt=="","law-only no AI");
var manual=await new Reviewer(new Settings{AiMode="manual"},"","").Run("쳇_","일반 검토 문장",true,CancellationToken.None);
Assert(manual.Status=="후보 요청 준비"&&manual.ManualPrompt.Contains("일반 검토 문장"),"manual candidate prompt no API");
var denied=false;
try{await new Reviewer(new Settings{AiMode="manual"},"","").Run("쳇_","일반 검토 문장",false,CancellationToken.None);}catch(InvalidOperationException){denied=true;}
Assert(denied,"manual consent required");
var localHandler=new FakeAiHandler();
var cloudHandler=new FakeAiHandler();
using var localClient=new HttpClient(localHandler);
using var cloudClient=new HttpClient(cloudHandler);
var localAi=new AiClient(new Settings{AiMode="local"},"must-not-send",localClient,cloudClient);
var answer=await localAi.Ask("테스트",new{document="예시"},CancellationToken.None);
Assert(answer.GetProperty("status").GetString()=="판단 유보","local AI JSON parse");
Assert(localHandler.Calls==2&&cloudHandler.Calls==0&&!localHandler.HadAuthorization,"loopback requests only and no API key");
var noAutoCall=false;
try{await new AiClient(new Settings{AiMode="law"},"",localClient,cloudClient).Ask("test",new{document=""},CancellationToken.None);}catch(InvalidOperationException){noAutoCall=true;}
Assert(noAutoCall&&cloudHandler.Calls==0,"law mode blocks AI");
var sample="국민기초생활보장 수급자가 교정시설에 수용 중인 것으로 확인되어 대상자의 수용에 관한 자료를 다음과 같이 요청하오니 처리하여 주시기 바랍니다.";
Assert(ReviewHints.Candidates(sample).Count==4,"correction inquiry search hints");
Assert(ReviewHints.Candidates("단순 인사말").Count==0,"no unrelated rule");
Assert(Commands.Normalize("이용·제공")==Commands.Normalize("이용ㆍ제공"),"middle dot normalization");
Assert(ReviewHints.ConditionalDraft(sample,[] )=="","no draft without official evidence");
var synthetic=new List<Evidence>{
    new("S1",new Citation(ReviewHints.Basic,"23조","2").Label,"제22조 준용 (가상 테스트)","20200101","https://www.law.go.kr/"),
    new("S2",new Citation(ReviewHints.Basic,"22조","4").Label,"교정 관련 협조 (가상 테스트)","20200101","https://www.law.go.kr/")
};
Assert(ReviewHints.ConditionalDraft(sample,synthetic).Contains("권한·범위"),"conditional draft with verified pair");
var unavailable=await new Reviewer(new Settings{AiMode="local"},"","").Run("쳇전문_",sample,true,CancellationToken.None);
Assert(unavailable.Status=="원문 조회 실패"&&unavailable.Rewrite==""&&unavailable.Candidates.Contains("23조")&&unavailable.Warnings.Any(x=>x.Contains("OC")),"no OC diagnostics and no invented draft");
var inline=InlineCommands.Split("쳇_문단검증국민기초생활보장 수급자 자료 요청");
Assert(inline.Command=="쳇_문단검증"&&inline.Text=="국민기초생활보장 수급자 자료 요청","inline Korean no-space command");
var trailing=InlineCommands.Split("검토할 문장 쳇_문단검증");
Assert(trailing.Command=="쳇_문단검증"&&trailing.Text=="검토할 문장","trailing inline command");
var whole=InlineCommands.Split("쳇전문_전체검증문서 내용");
Assert(whole.WantsFull&&whole.Text=="문서 내용","whole external document marker");
var direct=InlineCommands.Split("쳇_조문조회 국민기초생활 보장법 제23조");
Assert(direct.Text==""&&Commands.Parse(direct.Command).Mode=="조문조회","direct citation inline");
Assert(InlineCommands.Split("선택한 일반 문장").Text=="선택한 일반 문장","plain selection");
Assert(InlineCommands.RemoveFromDocument("첫 문장\n쳇전문_문단검증둘째 문장","쳇전문_문단검증")=="첫 문장\n둘째 문장","full document marker removal");
Assert(Commands.Parse("쳇_문단검증국민기초생활보장").Mode=="문단검증","main command no space");
Assert(HotkeySpec.TryParse("Ctrl+Shift+F9",out var shortcut)&&shortcut.Modifiers==0x4006&&shortcut.Key==0x78,"hotkey default mapping");
Assert(HotkeySpec.TryParse("Ctrl+Alt+K",out var custom)&&custom.Key==0x4B&&custom.Modifiers==0x4003,"hotkey custom mapping");
Assert(!HotkeySpec.TryParse("Ctrl+C",out _)&&!HotkeySpec.TryParse("Ctrl+F12",out _)&&!HotkeySpec.TryParse("Win+A",out _),"reserved or unsafe shortcut rejected");
Assert(HotkeySpec.TryParse("Alt+F5",out _)&&!HotkeySpec.TryParse("Ctrl+Ctrl+F9",out _),"modifier validation");
try{HotkeySpec.ParseSet(new[]{"Ctrl+Shift+F9","Ctrl+Shift+F9","Ctrl+Shift+F10"});throw new Exception("duplicate accepted");}catch(InvalidOperationException){Console.WriteLine("PASS duplicate shortcut rejected");}
Assert(HotkeySpec.Normalize(null).SequenceEqual(HotkeySpec.Defaults())&&HotkeySpec.Normalize(new[]{"bad"}).SequenceEqual(HotkeySpec.Defaults()),"hotkey migration defaults");
Assert(HotkeySpec.ParseSet(new[]{"Ctrl+Alt+K","Ctrl+Shift+F8","Alt+F7"}).Length==3,"three distinct custom shortcuts");
var autoSettings=new Settings{AiMode="local",ExternalAutoReview=true,ExternalOutput="insert"};
var draftFinding=new Finding("보완 권고","검토","검토용 문장",[],[]);
Assert(!ExternalReview.CanBackground(new Settings())&&ExternalReview.CanBackground(autoSettings),"background requires opt-in");
Assert(ExternalReview.CanInsert(autoSettings,"쳇_문단검증",draftFinding),"paragraph draft auto insert policy");
Assert(!ExternalReview.CanInsert(autoSettings,"쳇전문_전체검증",draftFinding),"whole review never auto insert");
Assert(!ExternalReview.CanInsert(autoSettings,"쳇_",draftFinding with{Rewrite=""}),"no empty draft insert");
Assert(!ExternalReview.CanInsert(autoSettings,"쳇_",draftFinding with{Status="원문 확인 · AI 검토 실패"}),"failed AI no auto insert");
Assert(!ExternalReview.CanInsert(autoSettings,"쳇_",draftFinding with{Warnings=["AI 응답에 검증되지 않은 출처 ID가 있어 자동 삽입을 중단했습니다."]}),"unverified reference no auto insert");
Assert(!ExternalReview.CanInsert(autoSettings,"쳇_",draftFinding with{Rewrite="123456-1234567"}),"sensitive draft blocked");
Assert(ExternalReview.IsSingleParagraph("문장")&&!ExternalReview.IsSingleParagraph("문장\r\n")&&!ExternalReview.IsSingleParagraph("표\t셀"),"selection fallback requires one paragraph");
Assert(ExternalReview.Draft(draftFinding).StartsWith("【검토용 수정 문안 · 보완 권고】"),"draft clearly labeled");
autoSettings.AiMode="openai";Assert(!ExternalReview.CanBackground(autoSettings)&&!ExternalReview.CanInsert(autoSettings,"쳇_",draftFinding),"paid AI still manual consent");
// Synthetic files only; verify caching, source identity, changes and local-only lookup.
var guideDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-guides-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(guideDir);
try{
    var guidePath=Path.Combine(guideDir,"2026_가상업무지침.txt");
    File.WriteAllText(guidePath,"가상 교정시설 수용 여부 확인과 급여 적정성 검토에 필요한 최소 자료를 요청한다. 실제 지침이 아닌 테스트 자료.");
    File.WriteAllText(Path.Combine(guideDir,"다른지침.txt"),"농업용 시설의 시설물 안전 점검과 정기적인 유지보수에 관한 가상 안내.");
    File.WriteAllText(Path.Combine(guideDir,"구형.hwp"),"not a real HWP");
    using(var zip=System.IO.Compression.ZipFile.Open(Path.Combine(guideDir,"2026_가상지침.hwpx"),System.IO.Compression.ZipArchiveMode.Create)){
        var entry=zip.CreateEntry("Contents/section0.xml");using var w=new StreamWriter(entry.Open());w.Write("<section><p><run><t>가상 교정시설 수용기간 확인을 위한 자료 요청 검토 기준.</t></run></p></section>");
    }
    using(var zip=System.IO.Compression.ZipFile.Open(Path.Combine(guideDir,"가상지침.docx"),System.IO.Compression.ZipArchiveMode.Create)){
        var entry=zip.CreateEntry("word/document.xml");using var w=new StreamWriter(entry.Open());w.Write("<document><body><p><r><t>가상 교정시설 급여 검토 문서 및 확인 자료.</t></r></p></body></document>");
    }
    var guideIndex=new GuidelineIndex();
    var initial=await guideIndex.SearchAsync(guideDir,"교정시설 수용 여부 급여 적정성",CancellationToken.None);
    Assert(initial.Info.Files==4&&initial.Info.Read==4&&initial.Info.Skipped==1&&initial.Sources.Any(g=>g.File=="2026_가상업무지침.txt"),"guideline indexing and Korean retrieval");
    Assert(initial.Sources.Any(g=>g.File.EndsWith(".hwpx"))&&initial.Sources.Any(g=>g.File.EndsWith(".docx")),"HWPX and DOCX extraction");
    var cached=await guideIndex.SearchAsync(guideDir,"교정시설 자료",CancellationToken.None);
    Assert(cached.Info.Reused==4&&cached.Info.Read==0,"guideline index cache reuse");
    var original=initial.Sources.First(g=>g.File=="2026_가상업무지침.txt");
    Assert(GuidelineIndex.ResolveFile(guideDir,original)==guidePath,"guideline source identity");
    Assert(GuidelineIndex.ResolveFile(guideDir,original with{File="../escape.txt"})==null,"source traversal denied");
    File.AppendAllText(guidePath," 변경된 테스트 문장");
    Assert(GuidelineIndex.ResolveFile(guideDir,original)==null,"stale guideline source denied");
    var unchanged=await guideIndex.SearchAsync(guideDir,"교정시설 수용 여부",CancellationToken.None);
    Assert(unchanged.Info.Read==0&&unchanged.Info.SnapshotReused&&unchanged.Info.Warnings.Any(w=>w.Contains("이전 발췌문")),"snapshot held until explicit refresh");
    var changed=await guideIndex.BuildAsync(guideDir,false,CancellationToken.None);
    Assert(changed.Read==1&&changed.Reused==3,"manual refresh only changed file");
    var guideSettings=new Settings{GuidelineFolder=guideDir,AiMode="law"};
    var guideResult=await new GuidelineReviewer(guideSettings,"",guideIndex).Run("교정시설 수용 여부",true,CancellationToken.None,null);
    Assert(guideResult.Status=="지침 검색 결과"&&guideResult.Guidelines?.Count>0,"guideline lookup without AI");
    Assert(Commands.Parse("쳇_지침검토").Mode=="지침검토"&&Commands.Parse("쳇_법령지침검토").Mode=="법령지침검토","guide command parser");
    Assert(InlineCommands.Split("쳇_지침검토교정시설 자료").Text=="교정시설 자료","guide inline command");
    Assert(AiClient.FitsLocalInput("테스트",new{text="짧은 입력"})&&!AiClient.FitsLocalInput("테스트",new{text=new string('가',4000)}),"guide local context budget");
    File.Delete(guidePath);
    await guideIndex.BuildAsync(guideDir,false,CancellationToken.None);
    var deleted=await guideIndex.SearchAsync(guideDir,"교정시설 자료",CancellationToken.None);
    Assert(!deleted.Sources.Any(g=>g.File=="2026_가상업무지침.txt"),"deleted guideline removed");
    if(OperatingSystem.IsWindows()){
        string diskRoot=Path.Combine(guideDir,"cache");
        var diskIndex=new GuidelineIndex(diskRoot);
        var diskInfo=await diskIndex.BuildAsync(guideDir,true,CancellationToken.None);
        Assert(diskInfo.Persistent&&File.Exists(Directory.GetFiles(Path.Combine(diskRoot,"guideline-index"),"*.dpapi").Single()),"encrypted guideline snapshot stored");
        var reopened=new GuidelineIndex(diskRoot);
        var snap=await reopened.SearchAsync(guideDir,"교정시설 자료",CancellationToken.None);
        Assert(snap.Info.SnapshotReused&&snap.Info.Read==0&&snap.Info.IndexedAt==diskInfo.IndexedAt,"guideline snapshot restored after restart");
    }
}finally{Directory.Delete(guideDir,true);}
var ownTag=new UIntPtr(12345u);
Assert(InputGuard.IsOwnKeyboard(0x10,ownTag,ownTag)&&!InputGuard.IsOwnKeyboard(0,ownTag,ownTag)&&!InputGuard.IsOwnKeyboard(0x10,new UIntPtr(1u),ownTag),"input guard ignores only own tagged injected keyboard events");
Assert(!InputGuard.IsDisruptiveMouse(0x0200)&&InputGuard.IsDisruptiveMouse(0x0201)&&InputGuard.IsDisruptiveMouse(0x020a),"mouse motion allowed but click and scroll block");
var boxFinding=new Finding("보완 권고","검토 의견 <script> & 한글","검토용 수정 문안 테스트",[],[],CheckPoints:"추가 확인");
var box=ReviewBox.Create(boxFinding,true);
Assert(box.PlainText.StartsWith("\r\n┌")&&box.PlainText.EndsWith("┘")&&box.PlainText.Contains("[검토 의견]")&&box.PlainText.Contains("[검토용 수정 문안]"),"review box text frame");
Assert(!box.ClipboardHtml.Contains("<script>")&&box.ClipboardHtml.Contains("&lt;script&gt;")&&box.ClipboardHtml.Contains("<table"),"review box HTML escapes untrusted text");
int Offset(string key)=>int.Parse(System.Text.RegularExpressions.Regex.Match(box.ClipboardHtml,key+@":(\d+)").Groups[1].Value);
var htmlBytes=System.Text.Encoding.UTF8.GetBytes(box.ClipboardHtml);
Assert(Offset("EndHTML")==htmlBytes.Length&&System.Text.Encoding.UTF8.GetString(htmlBytes[Offset("StartFragment")..Offset("EndFragment")]).StartsWith("<p"),"CF_HTML UTF-8 offsets");
Assert(!ReviewBox.CanCopy(boxFinding with{Summary="123456-1234567"}),"sensitive review box denied");
var boxSettings=new Settings{AiMode="local",ExternalAutoReview=true,ExternalOutput="insert"};
Assert(ReviewBox.CanInsert(boxSettings,"쳇_문단검증",draftFinding)&&!ReviewBox.CanInsert(boxSettings,"쳇전문_전체검증",draftFinding)&&!ReviewBox.CanInsert(boxSettings,"쳇_지침검토",draftFinding),"review box insertion policy");
Assert(ReviewBox.SafeFormat(null)=="rtf-mono"&&ReviewBox.SafeFormat("html")=="rtf-mono"&&ReviewBox.SafeFormat("rtf")=="rtf-mono"&&ReviewBox.SafeFormat("rtf-color")=="rtf-color"&&ReviewBox.SafeFormat("rtf-basic")=="rtf-basic"&&ReviewBox.SafeFormat("text")=="text","four styles and legacy RTF migration");
Assert(new Settings().ExternalBoxFormat=="rtf-mono"&&new Settings().ExternalStyleAuto,"monochrome and adaptive default");
var portraitStyle=EditorStyle.FromRtf(@"{\rtf1\ansi{\fonttbl{\f0\fnil\fcharset129 Malgun Gothic;}}{\colortbl;\red23\green54\blue80;}\paperw11906\paperh16838\margl1400\margr1400\f0\fs24\cf1 sample}");
var landscapeStyle=EditorStyle.FromRtf(@"{\rtf1\ansi\paperw11906\paperh16838\landscape\margl1400\margr1400\fs22 sample}");
Assert(portraitStyle.HasWidth&&portraitStyle.Width==9106&&portraitStyle.BodyPoints==12&&portraitStyle.Face=="Malgun Gothic"&&portraitStyle.Foreground==0x173650,"A4 portrait RTF font/page/color");
Assert(landscapeStyle.Width==14038&&landscapeStyle.BodyPoints==11,"A4 landscape RTF width");
Assert(!EditorStyle.FromRtf(@"{\rtf1\fs18 text\fs24 more}").HasWidth&&EditorStyle.FromRtf(@"{\rtf1\fs18 text\fs24 more}").Points==null,"missing or mixed source formatting");
var htmlStyle=EditorStyle.FromHtml("<span style='font-size:16px;color:#112233;background-color:#eeeeee'>sample</span>");
Assert(htmlStyle.BodyPoints==12&&htmlStyle.Foreground==0x112233&&htmlStyle.Background==0xeeeeee,"HTML source style fallback");
Assert(EditorStyle.OutputFormat("notepad","rtf-color")=="text"&&EditorStyle.OutputFormat("EXCEL","rtf-mono")=="excel-html"&&EditorStyle.OutputFormat("Hwp","rtf-mono")=="rtf-mono","editor compatible output");
var monoBox=ReviewBox.Create(boxFinding,true,portraitStyle);
var colorBox=ReviewBox.Create(boxFinding,true,portraitStyle,mono:false);
var basicBox=ReviewBox.Create(boxFinding,true,portraitStyle,basic:true);
Assert(monoBox.ClipboardRtf.Contains(@"\cellx9106")&&monoBox.ClipboardRtf.Contains(@"\fs24")&&monoBox.ClipboardRtf.Contains(@"\sl336\slmult1")&&monoBox.ClipboardRtf.Contains(@"\clpadl170")&&monoBox.ClipboardRtf.Contains(@"\red230\green230\blue230;"),"monochrome adaptive size, padding and line spacing");
Assert(colorBox.ClipboardRtf.Contains(@"\red23\green54\blue80;")&&colorBox.ClipboardHtml.Contains("#e8eef5")&&monoBox.ClipboardHtml.Contains("#e6e6e6"),"color and monochrome palettes");
Assert(basicBox.ClipboardRtf.Contains(@"\cellx8400")&&!basicBox.ClipboardRtf.Contains(@"\colortbl")&&monoBox.PlainText==basicBox.PlainText,"legacy RTF fallback and identical plain text");
Assert(box.ClipboardRtf.Contains(@"\trftsWidth2\trwWidth5000")&&box.ClipboardRtf.Contains(@"\cellx"+EditorStyle.MmToTwips(170)),"unknown page uses preferred width with 170mm fallback");
Assert(EditorStyle.Empty.ForWidth("portrait",170).Width==EditorStyle.MmToTwips(170)&&EditorStyle.Empty.ForWidth("landscape",170).Width==EditorStyle.MmToTwips(257)&&EditorStyle.Empty.ForWidth("custom",230).Width==EditorStyle.MmToTwips(230),"manual table width presets");
Assert(portraitStyle.ForWidth("auto",170).Width==9106&&EditorStyle.Empty.ForWidth("custom",999).Width==EditorStyle.MmToTwips(300),"automatic width retained and manual bounds");
var wideBox=ReviewBox.Create(boxFinding,true,EditorStyle.Empty.ForWidth("custom",230));
Assert(wideBox.ClipboardRtf.Contains(@"\cellx"+EditorStyle.MmToTwips(230))&&wideBox.ClipboardRtf.Contains(@"\trkeep")&&wideBox.ClipboardRtf.Contains(@"\keepn"),"wide table with page keep and section keep");
Assert(!ReviewBox.Create(boxFinding,true,keepTogether:false).ClipboardRtf.Contains(@"\trkeep"),"allow page breaks option");
Assert(box.ClipboardRtf.Contains(@"\clbrdrt\brdrs")&&box.ClipboardRtf.Contains(@"\clbrdrr\brdrs")&&box.ClipboardRtf.Contains(@"\clbrdrb\brdrs")&&box.ClipboardRtf.Contains(@"\clbrdrl\brdrs")&&box.ClipboardRtf.Contains(@"\cell\row"),"RTF native cell four border declarations");
if(OperatingSystem.IsWindows()){
    var ocDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-oc-test-"+Guid.NewGuid().ToString("N"));
    try{
        const string syntheticOc="synthetic-oc-test-not-real";
        OcStore.Save(ocDir,syntheticOc);
        Assert(OcStore.Load(ocDir).Value==syntheticOc&&OcStore.Load(ocDir).Saved,"DPAPI OC roundtrip");
        Assert(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(OcStore.PathFor(ocDir))).Contains(syntheticOc),"OC not stored as plaintext");
        OcStore.Save(ocDir,"second-synthetic-test");
        Assert(OcStore.Load(ocDir).Value=="second-synthetic-test","OC replacement");
        File.WriteAllText(OcStore.PathFor(ocDir),"corrupt");
        Assert(OcStore.Load(ocDir).Error&&!OcStore.Load(ocDir).Saved,"corrupt OC handling");
        OcStore.Clear(ocDir);Assert(!OcStore.Load(ocDir).Saved&&!File.Exists(OcStore.PathFor(ocDir)),"OC deletion");
    }finally{if(Directory.Exists(ocDir))Directory.Delete(ocDir,true);}
}else Console.WriteLine("SKIP DPAPI test (Windows only)");
var failureFinding=new Finding("원문 조회 실패","법령 후보는 찾았으나 원문 조회 실패","",[],["API 승인 상태 확인"],CheckPoints:"공식 원문 확인");
Assert(ReviewBox.IsLookupFailureNote(failureFinding)&&ReviewBox.CanInsert(boxSettings,"쳇_문단검증",failureFinding),"safe lookup-failure notes may be inserted");
Assert(ReviewBox.Create(failureFinding,false).PlainText.Contains("검증 미완료"),"failure note explicitly labeled");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇_문단검증",failureFinding with{Rewrite="미확인 법조항"}),"failed lookup cannot insert a revised draft");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇전문_전체검증",failureFinding),"failed whole document still no automatic insert");
Assert(ExternalReview.SameSingleParagraph("가상 문단","가상 문단\r\n")&&!ExternalReview.SameSingleParagraph("가상 문단","가상 문단\r\n다른 문단")&&!ExternalReview.SameSingleParagraph("가상 문단","가상 문단\r\n\r\n"),"selection tolerates exactly one trailing newline");
Assert(ExternalReview.SelectionBody("끝부분\r\n")=="끝부분"&&ExternalReview.SelectionBody("끝\r\n부분")==null,"suffix only single paragraph");
Assert(ExternalReview.EndProbe("가나다라마바사아자차")== (8,"다라마바사아자차"),"end probe last eight Korean characters");
Assert(ExternalReview.EndProbe("짧은 글")== (4,"짧은 글"),"end probe short paragraph");
Assert(ExternalReview.EndProbe("가😀나")== (3,"가😀나"),"end probe Unicode text elements");
var guideBox=new Finding("지침 · 보완 권고","지침 검토 의견", "",[],[],Guidelines:[new GuidelineEvidence("G1","가상지침.pdf","PDF 1쪽","가상 발췌문",123,456)]);
Assert(ReviewBox.CanInsert(boxSettings,"쳇_지침검토",guideBox),"guideline observation box can be inserted");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇_지침검토",guideBox with{Rewrite="미검증 수정문안"}),"no guideline-derived revised draft");
// v0.3.5: deterministic citation ordering and public-keyword discovery (synthetic API only).
var sortedLaw=LawOrder.Citations([new("가상법","23조","2"),new("가상법","22조","4"),new("가상법","2조","10"),new("가상법","2조","2"),new("가상법","2조의2"),new("가상법","2조","2"),new("가상법 시행령","1조")]);
Assert(sortedLaw.Select(x=>x.Article+":"+x.Paragraph).SequenceEqual(new[]{"2조:2","2조:10","2조의2:","22조:4","23조:2","1조:"}),"natural law hierarchy and duplicate citations");
var orderedDraft=ReviewHints.ConditionalDraft(sample,synthetic);
Assert(orderedDraft.IndexOf("제22조제4항",StringComparison.Ordinal)<orderedDraft.IndexOf("제23조제2항",StringComparison.Ordinal),"conditional draft ascending order");
var construction=LawDiscovery.Plan("불법건축물, 원상복구");
Assert(construction.Terms.SequenceEqual(new[]{"위반 건축물","원상회복","시정명령"}),"construction public synonym expansion");
Assert(ReviewHints.Candidates("불법건축물, 원상복구").Any(candidate=>candidate.Name=="건축법"&&candidate.Article=="79조"),"construction search hints");
Assert(LawDiscovery.Plan("가상의 비공개 입력","",false).Terms.Length==0,"arbitrary document text never becomes a search query");
Assert(LawDiscovery.Plan("","가상공개어",false).Terms.Length==0&&LawDiscovery.Plan("","가상공개어",true).Terms.SequenceEqual(new[]{"가상공개어"}),"explicit public keywords require consent");
Assert(LawDiscovery.Plan("","가상공개어, 가상조회어; 가상검토어/가상검색어",true).Terms.SequenceEqual(new[]{"가상공개어","가상조회어","가상검토어","가상검색어"}),"explicit keyword separators");
Assert(LawDiscovery.Plan("","가상공개어·가상조회어ㆍ가상검토어",true).Terms.SequenceEqual(new[]{"가상공개어","가상조회어","가상검토어"}),"Korean middle dot separators");
Assert(LawDiscovery.ShortKeywords("불법건축물, 원상복구")&&!LawDiscovery.ShortKeywords("자료를 확인하고, 처리하여 주시기 바랍니다"),"keyword query distinguished from prose");
Assert(Commands.Parse("쳇_법령검색 불법건축물, 원상복구").Mode=="법령검색","keyword command parsing");
var syntheticHits=new List<LawHit>{new("가상 건축법","10","eflaw","20200101","",""),new("전주시 가상 조례","11","ordin","20200101","전주시",""),new("타지역 가상 조례","12","ordin","20200101","서울특별시",""),new("가상 미래법","13","eflaw","29990101","","")};
var retrieved=new System.Collections.Concurrent.ConcurrentBag<string>();
var discovered=await LawDiscovery.Find(construction,"전주시",
    (term,target,ct)=>Task.FromResult(syntheticHits.Where(h=>h.Target==target).ToList()),
    (h,ct)=>{retrieved.Add(h.Id);return Task.FromResult(XDocument.Parse("<법령><조문단위><조문번호>79</조문번호><조문내용>제79조 위반 건축물에 대한 시정명령 및 원상회복 (가상)</조문내용></조문단위><조문단위><조문번호>99</조문번호><조문내용>제99조 관련 없는 예시</조문내용></조문단위></법령>"));},
    CancellationToken.None);
Assert(retrieved.OrderBy(x=>x).SequenceEqual(new[]{"10","11"})&&discovered.Sources.Count==2&&discovered.Sources.All(e=>e.Label.Contains("79조")),"current jurisdiction, article relevance, deduplicated requests");
Assert(LawDiscovery.Rank(discovered.Sources.Concat(discovered.Sources),construction).Count==2,"deduplicated search results");
var missingOcKeyword=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇_법령검색 불법건축물, 원상복구","",true,CancellationToken.None);
Assert(missingOcKeyword.Status=="조회 실패"&&missingOcKeyword.Rewrite==""&&missingOcKeyword.Sources.Count==0&&missingOcKeyword.Candidates.Contains("원상회복")&&missingOcKeyword.Warnings.Any(w=>w.Contains("OC")),"keyword search has OC diagnostics, no invented evidence");
// v0.3.7: safe incomplete-review box and complete-source AI input budgeting.
var aiFailedBox=new Finding("원문 확인 · AI 검토 실패","공식 원문 조회 완료, AI 검토 미완료","",synthetic,["AI 검토: 가상 오류"]);
Assert(ReviewBox.IsAiFailureNote(aiFailedBox)&&ReviewBox.CanInsert(boxSettings,"쳇_문단검증",aiFailedBox),"verified sources note on failed AI");
Assert(ReviewBox.Create(aiFailedBox,true).PlainText.Contains("검증 미완료")&&!ReviewBox.Create(aiFailedBox,true).PlainText.Contains("검토용 수정 문안"),"incomplete label and no draft");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇_문단검증",aiFailedBox with{Rewrite="미확인 문안"})&&!ReviewBox.CanInsert(boxSettings,"쳇전문_전체검증",aiFailedBox),"failed AI draft and whole document remain blocked");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇_문단검증",aiFailedBox with{Sources=[]})&&!ReviewBox.CanInsert(boxSettings,"쳇_문단검증",aiFailedBox with{ManualPrompt="수동 검토"}),"missing evidence and manual prompt remain blocked");
Assert(!ReviewBox.CanInsert(new Settings{AiMode="openai",ExternalAutoReview=true,ExternalOutput="insert"},"쳇_문단검증",aiFailedBox),"no automatic paid AI failure note");
var longSource=new Evidence("S99","가상 긴 조문",new string('가',3000),"20200101","https://www.law.go.kr/");
var shortSource=synthetic[0];
var fitting=Reviewer.FitCompleteSources(new[]{longSource,shortSource},selected=>AiClient.FitsLocalInput("테스트",new{sources=selected}));
Assert(fitting.Count==1&&fitting[0]==shortSource,"budget selects only whole fitting sources");
var failureBoxData=ReviewBox.Create(aiFailedBox,true);
Assert(ReviewBox.MatchesClipboard(failureBoxData,failureBoxData.PlainText,failureBoxData.ClipboardRtf,true),"complete clipboard box verified");
Assert(!ReviewBox.MatchesClipboard(failureBoxData,failureBoxData.PlainText,null,true)&&!ReviewBox.MatchesClipboard(failureBoxData,failureBoxData.PlainText+"다른 내용",failureBoxData.ClipboardRtf,true),"reject missing rich format or changed content");
Assert(ReviewBox.MatchesClipboard(failureBoxData,failureBoxData.PlainText,null,false),"explicit text fallback verified");
Console.WriteLine("All tests passed.");

sealed class FakeAiHandler:HttpMessageHandler {
    public int Calls;public bool HadAuthorization;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
        Calls++;HadAuthorization|=request.Headers.Authorization!=null;
        if(request.RequestUri?.Host!="127.0.0.1")throw new Exception("Unexpected non-loopback request");
        string result=request.RequestUri.AbsolutePath switch{
            "/api/tags"=>"{\"models\":[{\"name\":\"qwen2.5:7b\",\"size\":100}]}",
            "/api/chat"=>"{\"done\":true,\"done_reason\":\"stop\",\"message\":{\"content\":\"{\\\"status\\\":\\\"판단 유보\\\"}\"}}",
            _=>throw new Exception("Unknown endpoint")
        };
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(result)});
    }
}
