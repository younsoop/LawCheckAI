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
var modelList=AiClient.ParseLocalModels("""{"models":[{"name":"qwen2.5:7b","size":4700000000},{"model":"qwen2.5:3b","size":1900000000},{"name":"gemma3:4b","size":3000000000},{"name":"cloud-model","size":100},{"name":"remotealias","size":100,"remote_host":"example.com"},{"name":"empty","size":0},{"name":"bad","size":"oops"},{"name":"qwen2.5:3b","size":1900000000}]}""");
Assert(modelList.Select(x=>x.Name).SequenceEqual(new[]{"gemma3:4b","qwen2.5:3b","qwen2.5:7b"}),"installed local models only, sorted and deduplicated");
Assert(AiClient.ParseLocalModels("{\"models\":[]}").Length==0,"empty installed list");
Assert(!AiClient.IsLocalModelName("a:b:c")&&!AiClient.IsLocalModelName("a:b\n")&&AiClient.IsLocalModelName("qwen2.5:3b"),"model selection name validation");
Assert(Commands.ExtractCitations("「사회보장급여의 이용·제공 및 수급권자 발굴에 관한 법률」 제19조에 의거").Single().Article=="19조","extract explicit document citation");
Assert(Commands.ExtractCitations("법령 관련 문서").Count==0,"do not guess citations offline");
const string wrongBenefitCitation="국민기초생활보장법 제25조2항에 따라 국민기초생활보장 수급자의 소득인정액 및 생계급여 선정기준을 고려하여 생계급여 지급액을 결정하고자 합니다.";
var capturedBadCitation=Commands.ExtractCitations(wrongBenefitCitation).Single();
Assert(capturedBadCitation.Name=="국민기초생활보장법"&&capturedBadCitation.Article=="25조"&&capturedBadCitation.Paragraph=="2","unquoted law and compact paragraph extraction");
Assert(!Commands.HasUnresolvedCitation(wrongBenefitCitation)&&Commands.HasUnresolvedCitation("가상의 미등록법 제25조제2항에 따라 처리합니다."),"unresolved unquoted citation cannot pass silently");
Assert(Commands.ExtractCitations("기초생활보장법 제8조제3항 및 건축법 제79조제1항에 따라").Count==2,"multiple explicit law names");
Assert(ReviewHints.Candidates(wrongBenefitCitation).Any(x=>x.Name==ReviewHints.Basic&&x.Article=="8조"&&x.Paragraph=="3"),"livelihood amount candidate exact paragraph");
var surveyFixture=System.Xml.Linq.XDocument.Parse("<법령><조문단위><조문번호>25</조문번호><조문내용>제25조(조사 결과의 통보 등) 조사한 내용을 통보한다. 가상 테스트 원문.</조문내용></조문단위></법령>");
var surveyHit=new LawHit(ReviewHints.Basic,"synthetic-audit","eflaw","20200101","","");
var surveyEvidence=LawApi.ParseArticles(surveyFixture,surveyHit,new Citation(ReviewHints.Basic,"25조")).Single() with{Id="S99"};
Assert(ReviewHints.IsSurveyNoticeNotPayment(surveyEvidence)&&ReviewHints.IsLivelihoodAmountInquiry(wrongBenefitCitation),"actual text survey notice is not direct payment amount basis");
bool exactSurveyMissing=false;
try{LawApi.ParseArticles(surveyFixture,surveyHit,capturedBadCitation);}catch(InvalidOperationException){exactSurveyMissing=true;}
Assert(exactSurveyMissing,"missing exact second paragraph must not fall back to parent article");
var rejectedAudit=Reviewer.ValidateCitationChecks(System.Text.Json.JsonDocument.Parse("{\"citationChecks\":[{\"id\":\"S99\",\"verdict\":\"부적합\",\"reason\":\"조사 결과 통보와 지급액 산정은 다름\",\"quote\":\"조사한 내용을 통보한다\"}]}").RootElement,[surveyEvidence]);
var incompleteAudit=Reviewer.ValidateCitationChecks(System.Text.Json.JsonDocument.Parse("{\"status\":\"적합\",\"sourceIds\":[\"S99\"]}").RootElement,[surveyEvidence]);
var falseQuoteAudit=Reviewer.ValidateCitationChecks(System.Text.Json.JsonDocument.Parse("{\"citationChecks\":[{\"id\":\"S99\",\"verdict\":\"직접 관련\",\"reason\":\"급여액 산정\",\"quote\":\"생계급여 지급액을 정한다\"}]}").RootElement,[surveyEvidence]);
Assert(rejectedAudit.Complete&&rejectedAudit.Rejected&&!incompleteAudit.Complete&&!falseQuoteAudit.Complete,"per-citation semantic judgment required, regardless of global status");
// v0.5.9: recover a narrowly verified replacement without reusing the bad clause. Also exercise the API error distinction before any network access.
var livelihood2=new Evidence("S2",new Citation(ReviewHints.Basic,"8조","2").Label,"생계급여 수급권자의 소득인정액은 생계급여 선정기준 이하. 가상 시험 문구.","20200101","");
var livelihood3=new Evidence("S3",new Citation(ReviewHints.Basic,"8조","3").Label,"생계급여 최저보장수준은 생계급여와 소득인정액을 포함하여 선정기준 이상. 가상 시험 문구.","20200101","");
var replacementFinding=new Finding("보완 권고","인용 오류","",[surveyEvidence,livelihood2,livelihood3],[],BlockLegalDraft:true);
var replacementResult=Reviewer.WithRecommendedDraft(replacementFinding,wrongBenefitCitation,true);
Assert(replacementResult.RecommendedDraft.Contains("제8조제2항")&&replacementResult.RecommendedDraft.Contains("제8조제3항")&&!replacementResult.RecommendedDraft.Contains("제25조")&&replacementResult.BlockLegalDraft,"verified replacement review draft");
Assert(Reviewer.WithRecommendedDraft(replacementFinding with{Sources=[surveyEvidence,livelihood2]},wrongBenefitCitation,true).RecommendedDraft=="","missing exact replacement blocks legal draft");
Assert(Reviewer.WithRecommendedDraft(replacementFinding,wrongBenefitCitation+" 「건축법」 제1조",true).RecommendedDraft=="","extra citations block replacement");
Assert(LawApi.ResponseError(System.Xml.Linq.XDocument.Parse("<Response><result>사용자 정보 검증에 실패하였습니다.</result><msg>IP주소 등록</msg></Response>")).Contains("사용자 인증 실패"),"API error distinguished from zero search hits");
Assert(LawApi.ResponseError(System.Xml.Linq.XDocument.Parse("<LawSearch><totalCnt>0</totalCnt></LawSearch>"))=="","zero search results not authentication error");
Assert(new GuidelineProfile(wrongBenefitCitation).Domains.SequenceEqual(new[]{"국민기초생활보장"}),"explicit livelihood amount excludes unrelated welfare domains");
var structuredFixture=new GuidelineEvidence("G1","가상.txt","1","가상 생계급여 선정기준 확인",1,1);
var structuredResponse=System.Text.Json.JsonSerializer.SerializeToElement(new{status="보완 권고",opinions=new[]{new{id="G1",quote="생계급여 선정기준",opinion="선정기준 확인 필요"},new{id="G9",quote="생계급여 선정기준",opinion="잘못된 ID"}}});
var normalizedResponse=GuidelineReviewer.NormalizeGroundedResponse(structuredResponse,[structuredFixture]);
Assert(GuidelineReviewer.GroundingFailure(normalizedResponse,[structuredFixture])==""&&normalizedResponse.GetProperty("sourceIds").GetArrayLength()==1,"verified grounded guideline opinions keep valid rows only");
var invalidCitationResult=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇공문_",wrongBenefitCitation,true,CancellationToken.None);
Assert(invalidCitationResult.BlockLegalDraft&&invalidCitationResult.Summary.Contains("제25조제2항")&&invalidCitationResult.RecommendedDraft==""&&invalidCitationResult.Rewrite=="","unverified existing citation is prominently reported and not recycled as draft");
var invalidGroundsResult=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇근거_",wrongBenefitCitation,true,CancellationToken.None);
Assert(invalidGroundsResult.BlockLegalDraft&&invalidGroundsResult.Summary.Contains("제25조제2항"),"grounds command enforces existing citation audit");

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
var basicPlan=LawDiscovery.Plan("국민기초생활보장 수급자의 소득인정액 및 생계급여 선정기준을 고려하여 생계급여 지급액을 결정하고자 합니다.");
Assert(basicPlan.PrimaryLaws!.SequenceEqual(new[]{"국민기초생활 보장법","국민기초생활 보장법 시행령","국민기초생활 보장법 시행규칙"}),"explicit basic livelihood domain");
Assert(LawDiscovery.Plan("소득인정액 및 수급자").PrimaryLaws!.Length==0,"generic terms do not infer a specific program");
var exactRequested=new System.Collections.Concurrent.ConcurrentBag<string>();
var exactFetched=new System.Collections.Concurrent.ConcurrentBag<string>();
var welfareScoped=await LawDiscovery.Find(basicPlan,"전주시",
    (term,target,ct)=>throw new Exception("broad body search must not run"),
    (h,ct)=>{
        exactFetched.Add(h.Name);
        return Task.FromResult(XDocument.Parse("<법령><조문단위><조문번호>900</조문번호><조문내용>제900조 생계급여 및 소득인정액 (가상 테스트)</조문내용></조문단위><조문단위><조문번호>901</조문번호><조문내용>제901조 수급자 선정기준 및 지급액 (가상 테스트)</조문내용></조문단위></법령>"));
    },CancellationToken.None,
    (name,ct)=>{
        exactRequested.Add(name);
        return Task.FromResult(name.EndsWith("시행규칙")?
            new LawHit("가상 타분야 법률","wrong","eflaw","20200101","",""):
            new LawHit(name,name,"eflaw","20200101","",""));
    });
Assert(exactRequested.Count==3&&exactFetched.Count==2&&welfareScoped.Sources.Count==2&&welfareScoped.Sources.All(e=>e.Label.Contains("국민기초생활 보장법")&&e.Label.Contains("900조")),"exact welfare laws only; reject wrong legal name and generic-only provision");
var missingWelfare=await LawDiscovery.Find(basicPlan,"전주시",
    (term,target,ct)=>throw new Exception("no unrelated fallback"),
    (h,ct)=>throw new Exception("no document to fetch"),CancellationToken.None,
    (name,ct)=>throw new InvalidOperationException("가상 조회 실패"));
Assert(missingWelfare.Sources.Count==0&&missingWelfare.Warnings.Any(w=>w.Contains("확대하지 않았습니다")),"no unrelated fallback on failed exact lookup");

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
// v0.3.8 HWP complete-source comparison, never approve only a matching ending.
Assert(ExternalReview.SameSingleParagraph("가상 문단입니다.  ","가상 문단입니다.  \r\n"),"HWP complete paragraph allows one clipboard line ending");
Assert(!ExternalReview.SameSingleParagraph("앞 문단은 다릅니다. 동일한 마지막 여덟 글자","다른 내용입니다. 동일한 마지막 여덟 글자"),"HWP matching suffix cannot approve changed paragraph");
Assert(!ExternalReview.SameSingleParagraph("가상 문단입니다.  ","가상 문단입니다."),"HWP trailing spaces are not ignored");
Assert(!ExternalReview.SameSingleParagraph("가상 문단","가상 문단\r\n\r\n"),"HWP extra paragraph separator blocked");
Assert(!ExternalReview.SameSingleParagraph("가상 문단","앞부분 가상 문단"),"HWP partial selection blocked");
// v0.3.9 two primary commands and default proofreading.
Assert(Commands.PrimaryCommands.SequenceEqual(new[]{"쳇근거_","쳇공문_"}),"two public command choices");
Assert(Commands.Parse("쳇근거_불법건축물").Mode=="근거"&&Commands.Parse("쳇공문_자료 요청").Mode=="공문","new command parsing without space");
Assert(Commands.Parse("쳇전문_쳇공문_").Scope=="document"&&Commands.Parse("쳇전문_쳇공문_").Mode=="공문","whole scope preserves primary purpose");
var primaryInline=InlineCommands.Split("쳇공문_자료를 확인하여 주시기 바랍니다.");
Assert(primaryInline.Command=="쳇공문_"&&primaryInline.Text=="자료를 확인하여 주시기 바랍니다.","new official document inline");
var primaryWhole=InlineCommands.Split("쳇공문_자료를 확인하여 주시기 바랍니다.",true);
Assert(Commands.Parse(primaryWhole.Command).Scope=="document"&&primaryWhole.WantsFull,"new whole document capture");
var primaryGrounds=InlineCommands.Split("쳇근거_불법건축물, 원상복구");
Assert(Commands.Parse(primaryGrounds.Command).Query=="불법건축물, 원상복구"&&primaryGrounds.Text=="","explicit public keywords routed to command");
Assert(InlineCommands.Split("일반 문단").Command=="쳇근거_","default unmarked paragraph grounds");
Assert(new Settings().AutoStart,"Windows logon tray default");
Assert(InlineCommands.Split("일반 문단",false,"쳇공문_").Command=="쳇공문_","remembered default command for unmarked paragraph");
Assert(InlineCommands.Split("일반 문단",true,"쳇공문_").Command=="쳇전문_쳇공문_","remembered mode with whole scope");
Assert(InlineCommands.Split("쳇근거_일반 문장을 확인합니다.",false,"쳇공문_").Command=="쳇근거_","explicit marker overrides default");
Assert(Settings.SafeDefaultCommand("개인 문서")=="쳇근거_"&&Settings.SafeReviewScope("invalid")=="paragraph","only safe mode and scope persisted");

Assert(Reviewer.SafeProofread("자료 3건을 확인하였슴니다.","자료 3건을 확인하였습니다.")=="자료 3건을 확인하였습니다.","proofread preserves numbers");
Assert(Reviewer.SafeProofread("자료 3건을 확인합니다.","자료 4건을 확인합니다.")==""&&Reviewer.SafeProofread("자료를 확인합니다.","건축법 제79조에 따라 확인합니다.")=="","proofread rejects altered numbers and new law reference");
var primaryKeywordFailure=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇근거_불법건축물, 원상복구","",true,CancellationToken.None);
Assert(primaryKeywordFailure.Status=="조회 실패"&&primaryKeywordFailure.Candidates.Contains("원상회복")&&primaryKeywordFailure.Rewrite=="","new keyword lookup uses official-only route");
var primaryNoAi=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇공문_","가상 일반 문장입니다.",true,CancellationToken.None);
Assert(primaryNoAi.ProofreadStatus.Contains("AI 미사용")&&primaryNoAi.ProofreadStatus.Contains("로컬 규칙")&&primaryNoAi.Proofread=="","law-only honestly reports no proofreading AI");
var proofreadNote=new Finding("판단 유보","일반 문장 검토","",[],[],Proofread:"오류를 확인합니다.",ProofreadStatus:"AI 교정 제안 · 법적 판단과 별도");
Assert(ReviewBox.CanInsert(boxSettings,"쳇공문_",proofreadNote)&&ReviewBox.Create(proofreadNote,false).PlainText.Contains("맞춤법"),"separate correction suggestion box");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇전문_쳇공문_",proofreadNote),"whole document auto insertion still blocked");
// v0.4.0: group display without changing source identity or source IDs.
var groupedGuides=new List<GuidelineEvidence>{
    new("G1","가상지침.pdf","PDF 394쪽 · 문자 1~799","가상 1",100,200),
    new("G2","가상지침.pdf","PDF 70쪽 · 문자 641~1429","가상 2",100,200),
    new("G3","별도지침.pdf","PDF 302쪽","가상 3",200,300),
    new("G4","가상지침.pdf","PDF 436쪽","가상 4",100,200),
    new("G5","가상지침.pdf","PDF 70쪽 · 문자 1~799","가상 5",100,200),
    new("G6","다른폴더/가상지침.pdf","PDF 1쪽","가상 6",100,200)
};
var displayGroups=GuidelineDisplay.Group(groupedGuides);
Assert(displayGroups.Length==3&&displayGroups[0].ReferenceLine=="70쪽 [G5, G2] · 394쪽 [G1] · 436쪽 [G4]","group by file, numeric page and character order");
Assert(displayGroups[2].File=="다른폴더/가상지침.pdf"&&groupedGuides[0].Id=="G1","distinct relative paths and original source IDs");
var groupedBox=ReviewBox.Create(guideBox with{Guidelines=groupedGuides},false);
Assert(System.Net.WebUtility.HtmlDecode(groupedBox.ClipboardHtml).Contains("70쪽 [G5, G2] · 394쪽 [G1] · 436쪽 [G4]")&&!groupedBox.ClipboardHtml.Contains("가상지침.pdf")&&!groupedBox.PlainText.Contains("문자 641"),"compact grouped review box");
var groupedSections=GuidelineDisplay.Group(new GuidelineEvidence[]{
    new("G1","가상.hwpx","구역 10 · 문단 2~4","가상",1,2),
    new("G2","가상.hwpx","구역 2 · 문단 10~12 · 문자 1~800","가상",1,2)
});
Assert(groupedSections[0].Locations[0].Location=="구역 2 · 문단 10~12","HWPX section and paragraph retained");

// v0.4.1: language-only official draft survives an unresolved legal or guideline review.
const string sampleOfficial="국민기초생활보장 수급자의 급여 적정성 확인을 위하여 대상자의 교정시설 수용 여부 등 필요한 자료를 다음과 같이 요청하오니 회신하여 주시기 바랍니다.";
var unresolvedOfficial=new Finding("판단 유보","지침·법령 적용 여부 확인 필요","",[],[],Proofread:sampleOfficial,ProofreadStatus:"AI 검토: 변경 제안 없음");
var officialWording=Reviewer.WithRecommendedDraft(unresolvedOfficial,sampleOfficial,true);
Assert(officialWording.Status=="판단 유보"&&officialWording.Rewrite==""&&officialWording.RecommendedDraft.Contains("급여 적정성을 확인하기 위하여")&&officialWording.DraftNotice.Contains("근거 미확인"),"separate official draft survives uncertain legal result");
Assert(!officialWording.RecommendedDraft.Contains("제23조")&&!officialWording.RecommendedDraft.Contains("제22조"),"no fabricated legal basis in language draft");
Assert(Reviewer.WithRecommendedDraft(unresolvedOfficial,sampleOfficial,false).RecommendedDraft=="","no draft without consent");
var verifiedOfficial=unresolvedOfficial with{Rewrite="검증된 별도 수정 문안"};
Assert(Reviewer.WithRecommendedDraft(verifiedOfficial,sampleOfficial,true).RecommendedDraft=="","no duplicate recommendation for verified rewrite");
var failedOfficial=Reviewer.WithRecommendedDraft(new Finding("원문 조회 실패","공식 원문 미확인","",[],[]),sampleOfficial,true);
Assert(ReviewBox.IsLookupFailureNote(failedOfficial)&&failedOfficial.Rewrite==""&&failedOfficial.RecommendedDraft!="","failure note remains distinct from wording assistance");
var officialBox=ReviewBox.Create(failedOfficial,false);
Assert(officialBox.PlainText.Contains("추천 공문 문안")&&officialBox.PlainText.Contains("검증 미완료")&&!officialBox.PlainText.Contains("검토용 수정 문안"),"box shows separate draft and legal failure");
var ordinaryOfficial=Reviewer.WithRecommendedDraft(new Finding("판단 유보","검토","",[],[],Proofread:"자료를 확인하여 주시기 바랍니다."),"자료를 확인하여 주시기 바랍니다",true);
Assert(ordinaryOfficial.RecommendedDraft.EndsWith("\n\n2. 자료를 확인하여 주시기 바랍니다."),"generic official draft from safe proofread");
var noAiOfficial=Reviewer.WithRecommendedDraft(new Finding("판단 유보","검토","",[],[]),"일반 문서입니다.",true);
Assert(noAiOfficial.DraftIsOriginal&&noAiOfficial.RecommendedDraft.EndsWith("\n\n2. 일반 문서입니다.")&&noAiOfficial.DraftNotice.Contains("미완료"),"honest original fallback if no reliable draft");
// v0.4.2: presentation-only PDF name cleanup and numbered official drafts.
Assert(displayGroups[0].DisplayFile=="가상지침"&&displayGroups[0].Locations[0].DisplayLocation=="70쪽"&&displayGroups[0].File=="가상지침.pdf","PDF display cleaned without modifying lookup identity");
Assert(GuidelineDisplay.WarningLabel("가상지침.PDF: 텍스트 없음/민감정보 감지 단락 2개 제외")=="가상지침: 텍스트 없음/민감정보 감지 단락 2개 제외","warning display name cleaned");
var conditionalOfficial=Reviewer.WithRecommendedDraft(unresolvedOfficial with{Sources=synthetic},sampleOfficial,true);
Assert(conditionalOfficial.RecommendedDraft.StartsWith("1. 관련 근거 (적용 여부 확인 필요)")&&conditionalOfficial.RecommendedDraft.Contains("가. 「국민기초생활 보장법」 제22조제4항")&&conditionalOfficial.RecommendedDraft.Contains("나. 「국민기초생활 보장법」 제23조제2항")&&conditionalOfficial.RecommendedDraft.Contains("\n\n2. 국민기초생활보장"),"numbered conditional draft with retrieved pair in article order");
Assert(failedOfficial.RecommendedDraft.Contains("적용 근거 미확인")&&!failedOfficial.RecommendedDraft.Contains("제22조"),"no unverified citation");
var oneSourceOfficial=Reviewer.WithRecommendedDraft(unresolvedOfficial with{Sources=synthetic,DraftBasisIds=["S2"]},sampleOfficial,true);
Assert(oneSourceOfficial.RecommendedDraft.Contains("제22조제4항")&&!oneSourceOfficial.RecommendedDraft.Contains("제23조제2항"),"only validated basis ID listed");
var rejectedOfficial=Reviewer.WithRecommendedDraft(unresolvedOfficial with{Sources=synthetic,Status="부적합",DraftBasisIds=["S2"]},sampleOfficial,true);
Assert(!rejectedOfficial.RecommendedDraft.Contains("제22조제4항"),"rejected legal basis not reused");
// v0.4.3: HWP-specific selected paragraph with trailing blank marks.
Assert(ExternalReview.HwpSelection("가상 문단\r\n\r\n")==("가상 문단",2),"HWP allows two trailing line endings only for capture");
Assert(ExternalReview.HwpSelection("가상 문단\r\n\r\n\r\n").Body==null,"HWP excessive trailing marks rejected");
Assert(ExternalReview.HwpSelection("첫 문단\r\n둘째 문단\r\n").Body==null,"HWP internal paragraph separator rejected");
Assert(ExternalReview.HwpSelection("표\t셀\r\n").Body==null,"HWP table cells rejected");
Assert(ExternalReview.SameHwpSelection("가상 문단\r\n\r\n","가상 문단\r\n\r\n"),"HWP original block copied again exactly");
Assert(!ExternalReview.SameHwpSelection("가상 문단\r\n\r\n","가상 문단"),"HWP original selection mark count changed");
Assert(!ExternalReview.SameHwpSelection("가상 문단 \r\n","가상 문단\r\n"),"HWP trailing spaces preserved");
Assert(ExternalReview.HwpFullParagraphMatches("가상 문단\r\n\r\n","가상 문단"),"HWP rebuilt full paragraph excludes selected blank marks");
Assert(!ExternalReview.HwpFullParagraphMatches("가상 문단\r\n\r\n","가상 문단\r\n\r\n"),"HWP rebuilt block is not permitted to include extra paragraph marks");
Assert(!ExternalReview.HwpFullParagraphMatches("가상 문단\r\n\r\n","다른 가상 문단"),"HWP rebuilt paragraph must match entire body");
// v0.4.4: only a confirmed blank clipboard permits bounded previous-paragraph recovery.
Assert(ExternalReview.IsHwpBlankClipboard("")&&ExternalReview.IsHwpBlankClipboard("\r\n"),"blank HWP clipboard");
Assert(!ExternalReview.IsHwpBlankClipboard(null)&&!ExternalReview.IsHwpBlankClipboard(" ")&&!ExternalReview.IsHwpBlankClipboard("문단"),"unavailable or non-blank clipboard cannot authorize navigation");
Assert(ExternalReview.CanStepBackHwp("가상 문단\r\n",true,0)&&!ExternalReview.CanStepBackHwp("가상 문단\r\n",true,1),"one trailing break permits one recovery step");
Assert(ExternalReview.CanStepBackHwp("가상 문단\r\n\r\n",true,1)&&!ExternalReview.CanStepBackHwp("가상 문단\r\n\r\n",true,2),"two marks permit at most two recovery steps");
Assert(!ExternalReview.CanStepBackHwp("가상 문단",true,0)&&!ExternalReview.CanStepBackHwp("가상 문단\r\n",false,0),"no traversal without blank and trailing marks");
Assert(!ExternalReview.CanStepBackHwp("첫 문단\r\n둘째 문단\r\n",true,0),"multiple paragraphs cannot authorize traversal");
Assert(!ExternalReview.HwpFullParagraphMatches("가상 문단\r\n","다른 문단"),"recovered paragraph must equal original before paste");
// v0.4.5: independent wording path, bounded retry, original-only fallback.
const string retryBody="자료 3건을 확인하였슴니다.";
const string retryCorrected="자료 3건을 확인하였습니다.";
var retryFinding=new Finding("판단 유보","법령 검토 유보","",[],[]);
int wordingCalls=0;
var retryCompleted=await Reviewer.CompleteOfficialWordingAsync(retryFinding,retryBody,true,"local",token=>{
    wordingCalls++;return Task.FromResult(wordingCalls==1?"자료 4건을 확인하였습니다.":retryCorrected);
},CancellationToken.None);
Assert(wordingCalls==2&&retryCompleted.Proofread==retryCorrected&&retryCompleted.Status==retryFinding.Status,"retry rejects changed number and recovers independently");
var finalRetry=Reviewer.WithRecommendedDraft(retryCompleted,retryBody,true);
Assert(!finalRetry.DraftIsOriginal&&finalRetry.RecommendedDraft.EndsWith("\n\n2. "+retryCorrected)&&finalRetry.Rewrite=="","independent draft keeps legal status");
wordingCalls=0;
var priorCombinedFailure=retryFinding with{ProofreadStatus="교정안 안전 확인 실패"};
var exhaustedWording=await Reviewer.CompleteOfficialWordingAsync(priorCombinedFailure,retryBody,true,"local",token=>{
    wordingCalls++;throw new InvalidOperationException("가상 실패");
},CancellationToken.None);
Assert(wordingCalls==1&&exhaustedWording.Proofread==""&&exhaustedWording.ProofreadStatus.Contains("원문 유지"),"combined attempt gets one additional request");
var originalFallback=Reviewer.WithRecommendedDraft(exhaustedWording,retryBody,true);
Assert(originalFallback.DraftIsOriginal&&originalFallback.RecommendedDraft.StartsWith("※ 표현 교정 미완료")&&originalFallback.RecommendedDraft.EndsWith("\n\n2. "+retryBody),"copied fallback identifies unchanged original");
Assert(ReviewBox.Create(originalFallback,false).PlainText.Contains("원문 유지")&&ReviewBox.CanInsert(boxSettings,"쳇공문_",originalFallback),"labeled original draft box is permitted");
Assert(!ReviewBox.CanInsert(boxSettings,"쳇공문_",originalFallback with{Warnings=["AI 응답에 검증되지 않은 출처"]}),"invalid legal source guard still blocks auto insertion");
wordingCalls=0;
var reusedWording=await Reviewer.CompleteOfficialWordingAsync(retryCompleted,retryBody,true,"local",token=>{wordingCalls++;return Task.FromResult("");},CancellationToken.None);
Assert(wordingCalls==0&&reusedWording.Proofread==retryCorrected,"existing accepted wording reused without extra request");
foreach(var wordingMode in new[]{"law","manual"}){
    var skippedWording=await Reviewer.CompleteOfficialWordingAsync(retryFinding,retryBody,true,wordingMode,token=>{wordingCalls++;return Task.FromResult("");},CancellationToken.None);
    Assert(wordingCalls==0&&skippedWording.Proofread=="","no AI in "+wordingMode+" mode");
}
var consentDeniedWording=await Reviewer.CompleteOfficialWordingAsync(retryFinding,retryBody,false,"local",token=>{wordingCalls++;return Task.FromResult("");},CancellationToken.None);
Assert(wordingCalls==0&&Reviewer.WithRecommendedDraft(consentDeniedWording,retryBody,false).RecommendedDraft=="","no request or draft without consent");
using(var cancelledWording=new CancellationTokenSource()){
    cancelledWording.Cancel();
    bool wordingCancelled=false;
    try{await Reviewer.CompleteOfficialWordingAsync(retryFinding,retryBody,true,"local",token=>Task.FromResult(retryCorrected),cancelledWording.Token);}
    catch(OperationCanceledException){wordingCancelled=true;}
    Assert(wordingCancelled,"cancelled request does not create fallback");
}
var numberedVerified=retryCompleted with{Rewrite="1. 관련 근거\n  가. 가상 근거\n\n2. "+retryBody};
Assert(Reviewer.WithRecommendedDraft(numberedVerified,retryBody,true).Rewrite.EndsWith("\n\n2. "+retryCorrected),"existing numbered rewrite keeps references and updates exact body");
var numberedUncorrected=exhaustedWording with{Rewrite="1. 관련 근거\n  가. 가상 근거\n\n2. "+retryBody};
Assert(Reviewer.WithRecommendedDraft(numberedUncorrected,retryBody,true).Rewrite.StartsWith("※ 표현 교정 미완료"),"existing legal rewrite labels original when wording fails");
Assert(Reviewer.CheckProofread("3건","4건").Reason.Contains("숫자"),"explain numeric mismatch");
Assert(Reviewer.CheckProofread("건축법에 따라","주택법에 따라").Reason.Contains("법령"),"explain suspected law name mismatch");
Assert(Reviewer.CheckProofread("일반 문장","").Reason.Contains("없음"),"explain missing correction");
Assert(Reviewer.CheckProofread("일반 문장","가상\u0001문장").Reason.Contains("제어문자"),"explain invalid character");
Assert(Reviewer.CheckProofread("일반 문장","일반 문장").Reason=="","accepted correction has no rejection reason");
// v0.4.6: public reference material retains all original search text, including pattern-like values.
// Entirely synthetic test values; never use actual personal data in the test suite.
var publicGuideDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-public-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(publicGuideDir);
try{
    string publicText="가상 공개업무 지침 전화 안내 예시 010-0000-0000 및 가상 식별 형식 123456-1234567. 급여 자격 업무 요건을 확인한다.";
    Assert(Commands.Sensitive(publicText),"public fixture triggers document guard");
    File.WriteAllText(Path.Combine(publicGuideDir,"공개업무지침.txt"),publicText);
    File.WriteAllText(Path.Combine(publicGuideDir,"빈자료.txt"),"");
    var publicIndex=new GuidelineIndex();
    var publicSearch=await publicIndex.SearchAsync(publicGuideDir,"공개업무 급여 자격 요건",CancellationToken.None);
    Assert(publicSearch.Sources.Single().Text==publicText,"public guideline original retained without filtering or masking");
    Assert(publicSearch.Info.Warnings.All(w=>!w.Contains("민감정보"))&&publicSearch.Info.Skipped==1,"only genuinely unsearchable file warned");
    var publicRepeat=await publicIndex.SearchAsync(publicGuideDir,"공개업무 급여 자격 요건",CancellationToken.None);
    Assert(publicRepeat.Info.Read==0&&publicRepeat.Sources.Single().Text==publicText,"public guideline cache retains original");
    var publicSettings=new Settings{AiMode="law",GuidelineFolder=publicGuideDir};
    var publicReview=await new GuidelineReviewer(publicSettings,"",publicIndex).Run("공개업무 급여 자격 요건",true,CancellationToken.None,null);
    Assert(publicReview.Guidelines?.Single().Text==publicText,"public guideline result retains original");
    bool privateInputBlocked=false;
    try{await new GuidelineReviewer(publicSettings,"",publicIndex).Run("123456-1234567",true,CancellationToken.None,null);}
    catch(InvalidOperationException){privateInputBlocked=true;}
    Assert(privateInputBlocked,"review input privacy guard remains active");
    var validGuideJson=System.Text.Json.JsonSerializer.SerializeToElement(new{summary="가상 검토 [G1]",sourceIds=new[]{"G1"}});
    var invalidGuideJson=System.Text.Json.JsonSerializer.SerializeToElement(new{summary="가상 검토 [G2]",sourceIds=new[]{"G1"}});
    Assert(GuidelineReviewer.GroundingFailure(validGuideJson,publicSearch.Sources)=="","guideline citation accepted");
    Assert(GuidelineReviewer.GroundingFailure(invalidGuideJson,publicSearch.Sources).Contains("불일치"),"guideline citation mismatch distinguished");
    if(OperatingSystem.IsWindows()){
        var publicDisk=Path.Combine(publicGuideDir,"cache");
        await new GuidelineIndex(publicDisk).BuildAsync(publicGuideDir,true,CancellationToken.None);
        var restoredPublic=await new GuidelineIndex(publicDisk).SearchAsync(publicGuideDir,"공개업무 급여 자격 요건",CancellationToken.None);
        Assert(restoredPublic.Info.SnapshotReused&&restoredPublic.Sources.Single().Text==publicText,"public pattern-bearing source restored from DPAPI snapshot");
    }
}finally{Directory.Delete(publicGuideDir,true);}
// v0.4.7: domain relevance, diversity, spaced PDF-style Korean, controlled aliases, bounded batching.
var rankedGuideDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-ranked-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(rankedGuideDir);
try{
    var essentialFile="2026년 국민기초생활보장 사업안내.txt";
    var medicalFile="2026 의료급여사업 안내.txt";
    var wrongFile="국민기초생활보장 참고자료.txt";
    File.WriteAllText(Path.Combine(rankedGuideDir,essentialFile),"가상 부 양 의 무 자 조사 관련 절차와 예외에 대한 예시 자료입니다.");
    File.WriteAllText(Path.Combine(rankedGuideDir,medicalFile),string.Join("\n",Enumerable.Range(1,18).Select(n=>$"가상 의료급여 부양의무자 기준 {n}번 검토 사항. "+new string('가',700))));
    File.WriteAllText(Path.Combine(rankedGuideDir,"다른사업.txt"),"가상 부양능력 판정의 확인 예시와 관련된 자료입니다.");
    File.WriteAllText(Path.Combine(rankedGuideDir,wrongFile),"가상 농업 시설의 안전관리 기준과 정기점검 절차입니다.");
    File.WriteAllText(Path.Combine(rankedGuideDir,"2026년 국민기초생활보장 생계급여 안내.txt"),"가상 생계급여 선정기준과 소득인정액에 따라 지급액 검토.");
    File.WriteAllText(Path.Combine(rankedGuideDir,"2026년 기초연금 안내.txt"),"가상 생계급여 선정기준과 소득인정액에 따라 지급액 참고.");
    var rankedIndex=new GuidelineIndex();
    var focused=await rankedIndex.SearchAsync(rankedGuideDir,wrongBenefitCitation,CancellationToken.None);
    Assert(focused.Sources.Length>0&&focused.Sources.All(x=>x.File.Contains("국민기초생활보장")),"explicit livelihood search excludes other programs despite keyword overlap");
    var support=await rankedIndex.SearchAsync(rankedGuideDir,"부양의무자 기준",CancellationToken.None);
    Assert(support.Sources.First().File==essentialFile,"core basic-livelihood guide ranks first even with spaced extraction");
    Assert(support.Sources.Any(x=>x.File==medicalFile)&&support.Sources.Any(x=>x.File=="다른사업.txt"),"other relevant guides and controlled aliases retained");
    Assert(!support.Sources.Any(x=>x.File==wrongFile),"filename alone cannot invent a relevant source");
    Assert(support.CandidateCount>10&&support.CandidateCount<=30&&support.Sources.Length==10,"wider bounded diversified candidate selection");
    Assert(support.Sources.Select(x=>x.Id).Distinct().Count()==support.Sources.Length,"unique original reference IDs");
    var medicalSearch=await rankedIndex.SearchAsync(rankedGuideDir,"의료급여 부양의무자 기준",CancellationToken.None);
    Assert(medicalSearch.Sources.First().File==medicalFile&&medicalSearch.Sources.Any(x=>x.File==essentialFile),"explicit benefit takes priority without excluding basic guide");
    Assert(medicalSearch.Info.Read==0,"search reuses built index");
    var plan=GuidelineReviewer.PlanBatches("부양의무자 기준",support.Sources);
    Assert(plan.Length is >= 2 and <= 3&&plan.SelectMany(x=>x).First().File==essentialFile,"bounded batches preserve core guide priority");
    Assert(plan.SelectMany(x=>x).Select(x=>x.Id).Distinct().Count()==plan.Sum(x=>x.Length),"no repeated excerpt between AI batches");
    Assert(plan.All(x=>AiClient.FitsLocalInput(GuidelineReviewer.ReviewPrompt,new{document="부양의무자 기준",sources=x.Select(g=>new{g.Id,g.Text}).ToArray()})),"every AI batch fits original byte budget");
    Assert(new GuidelineProfile("한부모가족 아동양육비").Priority("2026년 한부모가족지원사업 안내.pdf")>0,"domain filename weight");
    Assert(new GuidelineProfile("농업 시설").Priority("국민기초생활보장 사업안내.pdf")==0,"unrecognized domain has no artificial preference");
}finally{Directory.Delete(rankedGuideDir,true);}
// v0.4.8: independent local rules, source pages, safe user overrides and writing-only references.
var spellingSample="회계년도 자료 50여명의 확인 결과를 회신하여 주시기바랍니다.";
var spellingFixed=Proofreading.Apply(spellingSample,"");
Assert(spellingFixed.Text=="회계 연도 자료 50여 명의 확인 결과를 회신하여 주시기 바랍니다."&&spellingFixed.RulesApplied==3,"offline spelling and whitespace rules");
Assert(spellingFixed.Notes.Contains("편람 41쪽")&&spellingFixed.Notes.Contains("매뉴얼 공문서 작성법 26쪽"),"verified spelling page references");
Assert(Reviewer.SafeProofread(spellingSample,spellingFixed.Text)==spellingFixed.Text,"offline rules preserve numbers and legal names");
var formattingProof=Proofreading.Apply("1.관련 근거\n2026. 2. 22(일)\n10만톤",""); // synthetic document
Assert(formattingProof.Text=="1. 관련 근거\n2026. 2. 22.(일)\n10만 톤","offline formatting rule and numeric preservation");
Assert(Proofreading.Apply("「회계년도」와 \"주시기바랍니다\"","").RulesApplied==0,"quoted literal preserved");
var styleOnly=Proofreading.Apply("허가를 득하여 업무를 시행합니다.","업무를 시행합니다 => 업무를 진행합니다");
Assert(styleOnly.RulesApplied==0&&styleOnly.Text=="허가를 득하여 업무를 시행합니다."&&styleOnly.Notes.Contains("권장 표현")&&styleOnly.Notes.Contains("사용자 사전"),"style and user dictionary suggestions do not override original");
Assert(Proofreading.Apply("가상회계년도자료","").RulesApplied==0,"no substring replacement in names");
bool badDictionary=false;
try{Proofreading.ParseUser("3건 => 4건");}catch(InvalidOperationException){badDictionary=true;}
Assert(badDictionary,"user dictionary numeric safety");
// Synthetic public-language regression: never include actual case names or personal records.
const string multiSpelling="- 가상 대상자는 정비대상자임. 가장역할을 하게되었음.\n- 경제적 어려움 뿐만 아니라 갈등 ,관계가 악화 되었고 몇십년째 산지 오래 되었다고 함.\n- 통장거래내역을 살펴 본 결과 주소를 둔적이 없으며, 등•초본과 인족공제내역, 등록내역을 확인함.";
var multiFixed=Proofreading.Apply(multiSpelling,"");
Assert(multiFixed.Text.Contains("정비 대상자임")&&multiFixed.Text.Contains("가장 역할을 하게 되었음")&&multiFixed.Text.Contains("어려움뿐만 아니라")&&multiFixed.Text.Contains("갈등, 관계가 악화되었고 몇십 년째 산 지 오래되었다고")&&multiFixed.Text.Contains("통장 거래 내역을 살펴본")&&multiFixed.Text.Contains("둔 적이")&&multiFixed.Text.Contains("등·초본과 인적공제 내역, 등록 내역"),"multi-paragraph factual spelling and punctuation regression");
Assert(Proofreading.Apply(multiFixed.Text,"").RulesApplied==0,"corrected document is idempotent");
var offlineMulti=await new Reviewer(new Settings{AiMode="law"},"","").Run("쳇공문_",multiSpelling,true,CancellationToken.None);
Assert(offlineMulti.Proofread==multiFixed.Text&&offlineMulti.RecommendedDraft.EndsWith(multiFixed.Text)&&offlineMulti.RecommendedChanges is {Length:>0}&&!offlineMulti.DraftIsOriginal,"offline recommendation contains real corrections and highlights");
var unchangedDraft=Reviewer.WithRecommendedDraft(new Finding("판단 유보","검토","",[],[],Proofread:"가상 문장.",ProofreadStatus:"AI 검토: 변경 제안 없음"),"가상 문장.",true);
Assert(unchangedDraft.DraftIsOriginal&&unchangedDraft.DraftNotice.Contains("원문 유지")&&unchangedDraft.RecommendedChanges is {Length:0},"unchanged AI result not called a correction");
int segmentCalls=0;
var segmented=await ProofreadSegments.RunAsync("- 자료 3건을 확인하였슴니다.\r\n- 자료 5건을 확인하였슴니다.\n- 가상 문서.",(chunk,ct)=>{
    segmentCalls++;
    return Task.FromResult(segmentCalls==1?"자료 3건을 확인하였습니다.":segmentCalls==2?"자료 6건을 확인하였습니다.":chunk);
},CancellationToken.None);
Assert(segmented.Total==3&&segmented.Completed==2&&segmented.Text=="- 자료 3건을 확인하였습니다.\r\n- 자료 5건을 확인하였슴니다.\n- 가상 문서.","section failure retains text, bullet order, numeric data and completed corrections");
Assert(ProofreadSegments.Validate("가상 기록을 확인하였으나 결과는 미확정 상태이므로 나중에 다시 검토할 계획입니다.","결정 완료").Text=="","large content deletion rejected");
Assert(ProofreadSegments.Validate("「가상 자료」를 확인합니다.","「가상 기록」을 확인합니다.").Text=="","quoted document name preserved");
var longSegment=string.Join(" ",Enumerable.Repeat("가상 문서 안내 문장입니다.",100));
var longResult=await ProofreadSegments.RunAsync(longSegment,(chunk,ct)=>Task.FromResult(chunk),CancellationToken.None);
Assert(longResult.Total>1&&longResult.Text==longSegment,"long text splits without dropping spaces or content");
var segmentLimit=await ProofreadSegments.RunAsync(string.Join("\n",Enumerable.Repeat("- 가상 문장입니다.",10)),(chunk,ct)=>Task.FromResult(chunk),CancellationToken.None);
Assert(segmentLimit.Total==10&&segmentLimit.Completed==8&&segmentLimit.Reason.Contains("한도"),"bounded document proofreading and honest partial result");
var writingDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-writing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(writingDir);
try{
    File.WriteAllText(Path.Combine(writingDir,"가상공문편람.txt"),"맞춤법 띄어쓰기 문장 표현 공공언어 문서 작성의 가상 참고자료.");
    var writingHits=await WritingReference.Find(writingDir,"회신하여 주시기바랍니다.",CancellationToken.None,new GuidelineIndex());
    Assert(writingHits.Length==1&&writingHits[0].File=="가상공문편람.txt","writing reference separate lookup");
}finally{Directory.Delete(writingDir,true);}
var proofBox=ReviewBox.Create(draftFinding with{ProofreadNotes=spellingFixed.Notes,WritingReferences="가상 참고 3쪽",Proofread=spellingFixed.Text},false);
Assert(proofBox.PlainText.Contains("교정 내역 및 권장 표현")&&proofBox.PlainText.Contains("가상 참고 3쪽"),"review box includes proofread reasons and reference pages");
// v0.5.10: multiple named programs, notification vs entitlement and source coverage.
const string multiNotice="2026년 12월 복지대상자 급여(장애인급여, 한부모양육비, 기초연금)를 지급함에 있어 소득인정액 변동 등에 따른 급여 증액 및 환수 대상자를 붙임과 같이 알려드리니 급여지급 업무에 참고하시기 바랍니다.";
var multiPlan=LawDiscovery.Plan(multiNotice);
var multiFamilies=LawDiscovery.Families(multiPlan);
Assert(multiFamilies.Order().SequenceEqual(new[]{"기초연금법","장애인복지법","장애인연금법","한부모가족지원법"}.Order()),"all explicit benefits recognized including ambiguous disability");
Assert(ReviewHints.IsChangeNotice(multiNotice)&&ReviewHints.ContextSummary(multiNotice).Contains("2026년 12월")&&ReviewHints.BenefitCheckPoints(multiNotice).Contains("가구"),"notice purpose month and possible factors");
Assert(!multiPlan.Terms.Any(t=>t.Contains("2026"))&&multiPlan.Groups.Any(g=>g[0]=="환수"),"date excluded from public search; action terms added");
var multiEvidence=multiFamilies.SelectMany((f,i)=>Enumerable.Range(1,3).Select(j=>new Evidence("MS"+i+j,new Citation(f,j+"조").Label,"가상 급여의 변경 또는 환수에 관한 테스트 근거","20200101",""))).ToArray();
var multiRanking=LawDiscovery.Rank(multiEvidence,multiPlan);
Assert(multiRanking.Select(LawDiscovery.Family).Distinct().Count()==4&&multiRanking.Count==8,"balanced source coverage across all four law families");
var multiDraft=Reviewer.WithRecommendedDraft(new Finding("판단 유보","업무 통보","",[],[]),multiNotice,true);
Assert(multiDraft.RecommendedDraft.Contains("지급과 관련하여")&&multiDraft.RecommendedDraft.Contains("급여 지급 업무")&&!multiDraft.RecommendedDraft.Contains("관련 근거")&&!multiDraft.RecommendedDraft.Contains("가구"),"notice wording preserves actual stated reasons without invented citations or factors");
var multiProfile=new GuidelineProfile(multiNotice);
Assert(multiProfile.FocusMulti&&multiProfile.Domains.Length==4&&multiProfile.Priority("2026 주거급여 사업안내.pdf")==0,"explicit multiple guidelines do not expand by shared income term");
var multiQuote=new Evidence("S1","가상법 제1조","가상 급여 변경 사유 확인","20200101","");
var groundedJson=System.Text.Json.JsonSerializer.SerializeToElement(new{opinions=new[]{new{id="S1",quote="급여 변경 사유",opinion="실제 사유를 확인하세요."},new{id="S9",quote="급여 변경 사유",opinion="다른 분야의 미확인 근거"}}});
Assert(Reviewer.GroundedLawOpinion(groundedJson,[multiQuote])=="실제 사유를 확인하세요. [S1]","only own batch source with verified excerpt accepted");
// v0.5.11: an exact topic is a mandatory gate, not just a score bonus.
const string correctionQuery="국민기초생활보장 수급자 중 교정시설 입소자로 파악된 대상자가 있어「사회보장급여의 이용·제공 및 수급권자 발굴에 관한 법률」제19조에 의거, 교정시설 수용 여부를 확인 의뢰하오니 회신하여 주시기 바랍니다.";
var correctionPlan=LawDiscovery.Plan(correctionQuery);
Assert(correctionPlan.Focus is {Length:1}&&correctionPlan.Focus[0][0]=="교정시설","correction topic extracted independently of legal title");
var unrelatedCorrection=new Evidence("Z1",new Citation(ReviewHints.Basic,"99조").Label,"국민기초생활보장 수급자 사회보장급여 부양능력 자활사업 외국에 체류한 기간", "20200101","");
var matchingCorrection=new Evidence("Z2",new Citation(ReviewHints.Basic,"22조","4").Label,"교정 등 관련 전산망 또는 자료를 이용하려는 경우 협조 요청", "20200101","");
Assert(LawDiscovery.Rank([unrelatedCorrection,matchingCorrection],correctionPlan).Select(e=>e.Id).SequenceEqual(new[]{"Z2"}),"correction laws gate unrelated welfare rules");
Assert(LawDiscovery.Rank([unrelatedCorrection],correctionPlan).Count==0,"no unrelated fallback when correction evidence missing");
Assert(ReviewHints.TopicMatches("국외 체류 기간",ReviewHints.FocusTopics("국민기초생활보장 해외 체류"))&&!ReviewHints.TopicMatches("교정시설 수용",ReviewHints.FocusTopics("국민기초생활보장 해외 체류")),"reverse topic gating for travel inquiry");
var correctionGuideDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-focus-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(correctionGuideDir);
try{
    File.WriteAllText(Path.Combine(correctionGuideDir,"국민기초생활보장 사업안내.txt"),"국민기초생활보장 해외 체류 기간과 부양능력 자활사업 공통서식 가상 지침.");
    File.WriteAllText(Path.Combine(correctionGuideDir,"국민기초생활보장 교정.txt"),"교정시설 수용 여부 확인 및 자료 협조 요청 가상 지침.");
    var relevantGuides=await new GuidelineIndex().SearchAsync(correctionGuideDir,correctionQuery,CancellationToken.None);
    Assert(relevantGuides.Sources.Length==1&&relevantGuides.Sources[0].File.EndsWith("교정.txt"),"exclude unrelated same-program guideline files");
    var mixedGuide=new GuidelineEvidence("G1","국민기초생활보장 교정.txt","1","교정시설 수용 여부 확인. 해외 체류 기간 초과.",1,1);
    var irrelevantOpinion=System.Text.Json.JsonSerializer.SerializeToElement(new{status="판단 유보",opinions=new[]{new{id="G1",quote="해외 체류 기간 초과",opinion="해외 체류 기간 초과를 확인하세요."},new{id="G1",quote="교정시설 수용 여부",opinion="해외 체류 기간 초과를 확인하세요."},new{id="G1",quote="교정시설 수용 여부",opinion="교정시설 수용 여부를 확인하세요."}}});
    var filteredOpinions=GuidelineReviewer.NormalizeGroundedResponse(irrelevantOpinion,[mixedGuide],correctionQuery);
    Assert(filteredOpinions.GetProperty("summary").GetString()=="교정시설 수용 여부를 확인하세요. [G1]","reject unrelated opinion even with valid source ID and quote");
}finally{Directory.Delete(correctionGuideDir,true);}
var correctionReplacement=Reviewer.WithRecommendedDraft(new Finding("판단 유보","인용 근거 확인 필요","",synthetic,[],BlockLegalDraft:true),correctionQuery,true);
Assert(correctionReplacement.BlockLegalDraft&&correctionReplacement.RecommendedDraft.Contains("제22조제4항")&&correctionReplacement.RecommendedDraft.Contains("제23조제2항")&&!correctionReplacement.RecommendedDraft.Contains("제19조")&&correctionReplacement.RecommendedDraft.Contains("수용 여부"),"verified conditional correction citation replacement");
Assert(Reviewer.WithRecommendedDraft(new Finding("판단 유보","인용 근거 확인 필요","",[synthetic[0]],[],BlockLegalDraft:true),correctionQuery,true).RecommendedDraft=="","missing correction pair must not produce replacement");
// Unknown administrative topics: no local model required for deterministic tests.
const string committeeText="국민기초생활보장법 제20조, 같은 법 시행령 제29조제2항 규정에 따라 2026년 12월 중 지방생활보장위원회 심의를 요청하고자 합니다.";
var committeeCites=Commands.ExtractCitations(committeeText);
Assert(committeeCites.Count==2&&committeeCites.Any(c=>Commands.Normalize(c.Name)=="국민기초생활보장법시행령"&&c.Article=="29조"&&c.Paragraph=="2")&&!Commands.HasUnresolvedCitation(committeeText),"relative regulation citation resolved");
Assert(Commands.HasUnresolvedCitation("같은 법 시행령 제29조제2항")&&Commands.HasUnresolvedCitation("국민기초생활보장법 제20조. 같은 법 시행령 제29조제2항"),"ambiguous relative citation stays unresolved");
var committeeIntent=DocumentIntentAnalyzer.FromResponse(committeeText,System.Text.Json.JsonSerializer.SerializeToElement(new{purpose="심의·의결 요청",concepts=new[]{"지방생활보장위원회","교정시설","국민기초생활보장"}}));
Assert(committeeIntent.Purpose=="심의·의결 요청"&&committeeIntent.Concepts.SequenceEqual(new[]{"지방생활보장위원회"}),"AI intent accepts only specific source concept");
var committeePlan=LawDiscovery.Plan(committeeText,intent:committeeIntent);
Assert(committeePlan.Focus is {Length:1}&&committeePlan.Focus[0].Contains("생활보장위원회")&&!committeePlan.Terms.Any(t=>t.Contains("위원회")),"new concept is local retrieval gate not API query");
var committeeSource=new Evidence("C1",new Citation(ReviewHints.Basic,"20조").Label,"가상 테스트: 생활보장위원회 심의 및 의결", "20200101","");
Assert(LawDiscovery.Rank([unrelatedCorrection,committeeSource],committeePlan).Select(e=>e.Id).SequenceEqual(new[]{"C1"}),"new topic law ranking excludes unrelated program grounds");
int intentCalls=0;
Task<System.Text.Json.JsonElement> IntentStub(string prompt,object data,CancellationToken ct){
    intentCalls++;
    return Task.FromResult(System.Text.Json.JsonSerializer.SerializeToElement(new{purpose="심의·의결 요청",concepts=new[]{"지방생활보장위원회"}}));
}
var freeIntent=await DocumentIntentAnalyzer.Analyze(committeeText,true,"local",IntentStub,CancellationToken.None);
Assert(intentCalls==1&&freeIntent.Concepts.Contains("지방생활보장위원회"),"unknown topic one local extraction call");
foreach(var mode in new[]{"law","manual","openai"})await DocumentIntentAnalyzer.Analyze(committeeText,true,mode,IntentStub,CancellationToken.None);
await DocumentIntentAnalyzer.Analyze(committeeText,false,"local",IntentStub,CancellationToken.None);
Assert(intentCalls==1,"no additional paid or unconsented extraction");
var fallbackIntent=await DocumentIntentAnalyzer.Analyze(committeeText,true,"local",(p,d,t)=>Task.FromException<System.Text.Json.JsonElement>(new InvalidOperationException("test")),CancellationToken.None);
Assert(fallbackIntent.Concepts.Contains("지방생활보장위원회")&&fallbackIntent.Method.Contains("미완료"),"local model failure retains compound rule");
var partialIntent=await DocumentIntentAnalyzer.Analyze(committeeText+new string('가',9000),true,"local",IntentStub,CancellationToken.None);
Assert(partialIntent.Method.Contains("문서 일부")&&DocumentIntentAnalyzer.Focus(committeeText,partialIntent).Length==0,"bounded partial extraction cannot hard gate full document");
var committeeGuideDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-intent-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(committeeGuideDir);
try{
    File.WriteAllText(Path.Combine(committeeGuideDir,"국민기초생활보장 사업안내.txt"),"국민기초생활보장 해외 체류 기간과 부양능력 자활사업 공통서식 가상 지침.");
    File.WriteAllText(Path.Combine(committeeGuideDir,"국민기초생활보장 위원회.txt"),"지방생활보장위원회 심의 안건과 회의 운영에 관한 가상 지침.");
    var committeeGuides=await new GuidelineIndex().SearchAsync(committeeGuideDir,committeeText,CancellationToken.None,committeeIntent);
    Assert(committeeGuides.Sources.Length==1&&committeeGuides.Sources[0].File.EndsWith("위원회.txt"),"new topic guideline gate");
}finally{Directory.Delete(committeeGuideDir,true);}
// v0.5.12: restrict named-program sources BEFORE ranking, including unknown filenames.
const string housingInquiry="「사회보장급여의 이용·제공 및 수급권자 발굴에 관한 법률」 제7조제4항에 의거, 주거급여 수급자 중 소득변동 및 급여의 적정성을 확인하고자 산재보험 지급 상세내역을 확인하고자 보험급여원부를 의뢰하오니, 2026.12.9.(수)까지 회신하여 주시기 바랍니다.";
var housingProfile=new GuidelineProfile(housingInquiry);
Assert(housingProfile.RestrictFiles&&housingProfile.ExplicitDomains.SequenceEqual(new[]{"주거급여"})&&housingProfile.AllowedDomains.ToHashSet().SetEquals(new[]{"주거급여","국민기초생활보장","사회보장급여 공통업무"}),"housing only permits three guideline families");
Assert(ReviewHints.IsDataInquiry(housingInquiry)&&!ReviewHints.IsBenefitChange(housingInquiry)&&ReviewHints.Purpose(housingInquiry)=="자료 확인·업무 협조"&&ReviewHints.BenefitCheckPoints(housingInquiry)=="","request about income change is not an actual benefit change");
Assert(ReviewHints.FocusTopics(housingInquiry).Single()[0]=="산재보험"&&ReviewHints.TopicMatches("산업재해보상보험 지급 자료",ReviewHints.FocusTopics(housingInquiry)),"insurance record topic and statutory alias");
var housingGuideDir=Path.Combine(Path.GetTempPath(),"LawCheckAI-housing-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(housingGuideDir);
try{
    string[] relatedFiles=["★ 2026년 주거급여 사업안내.txt","★ 2026년 국민기초생활보장 사업안내.txt","★ 2026년 사회보장급여공통업무 안내.txt"];
    string[] unrelatedFiles=["2026년 장애인연금 사업안내(최종).txt","2026년 한부모가족지원사업 안내.txt","2026년 긴급복지지원사업 안내.txt","2026년 기초연금 사업안내.txt","2026년 의료급여 사업안내.txt","자료분류미확인.txt","국민기초생활보장 제도의 이해.txt"];
    int housingFixtureNumber=0;
    foreach(var file in relatedFiles.Concat(unrelatedFiles))
        File.WriteAllText(Path.Combine(housingGuideDir,file),"가상 시험 "+(++housingFixtureNumber)+" 주거급여 수급자 소득 변동 확인에 필요한 산업재해보상보험 지급 내역 및 보험급여원부 자료 요청.");
    const string irrelevantHousingFile="주거급여 사업안내 해외 체류.txt";
    File.WriteAllText(Path.Combine(housingGuideDir,irrelevantHousingFile),"주거급여 수급자 소득 변동 적정성 확인 및 해외 체류 기간. 가상 시험.");
    var housingIndex=new GuidelineIndex();
    var housingHits=await housingIndex.SearchAsync(housingGuideDir,housingInquiry,CancellationToken.None);
    Assert(housingHits.CandidateCount==3&&housingHits.Sources.Select(g=>g.File).ToHashSet().SetEquals(relatedFiles),"even exact topic overlap in unrelated files cannot enter housing search");
    var outsideSource=new GuidelineEvidence("G99",unrelatedFiles[0],"1","산재보험 지급 내역을 확인",1,1);
    var officialSource=new GuidelineEvidence("G98",relatedFiles[0],"1","산재보험 지급 내역을 확인",1,1);
    var housingOpinion=System.Text.Json.JsonSerializer.SerializeToElement(new{status="판단 유보",opinions=new[]{new{id="G99",quote="산재보험 지급 내역",opinion="산재보험 지급 내역을 확인하세요."},new{id="G98",quote="산재보험 지급 내역",opinion="산재보험 지급 내역을 확인하세요."}}});
    var verifiedHousing=GuidelineReviewer.NormalizeGroundedResponse(housingOpinion,[outsideSource,officialSource],housingInquiry);
    Assert(verifiedHousing.GetProperty("summary").GetString()=="산재보험 지급 내역을 확인하세요. [G98]","AI cannot cite a wrong-program source even with a valid quote");
    foreach(var file in relatedFiles)File.Delete(Path.Combine(housingGuideDir,file));
    var noHousing=await new GuidelineIndex().SearchAsync(housingGuideDir,housingInquiry,CancellationToken.None);
    Assert(noHousing.Sources.Length==0&&noHousing.CandidateCount==0,"no fallback to unrelated sources if permitted relevant passages are absent");
    var housingIncomeProfile=new GuidelineProfile("주거급여 수급자 소득인정액 확인");
    Assert(housingIncomeProfile.AllowedDomains.ToHashSet().SetEquals(housingProfile.AllowedDomains),"shared income concepts cannot expand explicit housing scope");
}finally{Directory.Delete(housingGuideDir,true);}
// v0.5.13: an actual official source pair, not a model's blanket verdict,
// controls this narrowly scoped cooperation-request draft. Synthetic fixtures.
var socialFixtureHit=new LawHit(ReviewHints.Social,"synthetic","eflaw","20261008","","");
var socialFixtureXml=XDocument.Parse("""
<법령>
  <조문단위><조문번호>7</조문번호><조문내용>제7조(가상 시험 조문)</조문내용><항><항번호>④</항번호><항내용>보장기관의 장은 산업재해보상보험 관련 자료를 이용할 경우 협조를 요청할 수 있다. 가상 시험.</항내용></항></조문단위>
  <조문단위><조문번호>19</조문번호><조문내용>제19조(가상 시험 조문)</조문내용><항><항번호>①</항번호><항내용>수급자에 대한 사회보장급여의 적정성을 확인하기 위하여 제7조제1항의 정보를 조사할 수 있다. 가상 시험.</항내용></항><항><항번호>②</항번호><항내용>제7조제2항부터 제5항까지 준용한다. 가상 시험.</항내용></항></조문단위>
</법령>
""");
var socialCooperation=LawApi.ParseArticles(socialFixtureXml,socialFixtureHit,new Citation(ReviewHints.Social,"7조","4")).Single() with{Id="S71"};
var socialInvestigation=LawApi.ParseArticles(socialFixtureXml,socialFixtureHit,new Citation(ReviewHints.Social,"19조")).Single() with{Id="S72"};
var socialSources=new List<Evidence>{socialInvestigation,socialCooperation};
var socialDraftFinding=new Finding("보완 권고","조건 검토","",socialSources,[],BlockLegalDraft:true);
var expectedHousingDraft="1. 관련 근거\n   가. 「사회보장급여의 이용·제공 및 수급권자 발굴에 관한 법률」 제7조제4항\n   나. 「사회보장급여의 이용·제공 및 수급권자 발굴에 관한 법률」 제19조\n\n2. 위 관련 근거에 따라 주거급여 수급자의 소득 변동 여부 및 급여의 적정성을 확인하기 위하여 산재보험 급여 지급 상세 내역(보험급여원부)을 요청하오니, 2026. 12. 9.(수)까지 회신하여 주시기 바랍니다.";
Assert(ReviewHints.Candidates(housingInquiry).Any(x=>x.Article=="7조"&&x.Paragraph=="4"&&x.Name==ReviewHints.Social)&&ReviewHints.Candidates(housingInquiry).Any(x=>x.Article=="19조"&&x.Paragraph==""&&x.Name==ReviewHints.Social),"explicit procedural cross-reference exact candidates");
var housingDraftFinding=Reviewer.WithRecommendedDraft(socialDraftFinding,housingInquiry,true);
Assert(housingDraftFinding.RecommendedDraft==expectedHousingDraft&&housingDraftFinding.DraftBasisIds!.SequenceEqual(new[]{"S71","S72"}),"requested numbered housing draft exact text and full law names");
Assert(Reviewer.WithRecommendedDraft(socialDraftFinding,housingInquiry.Replace("2026.12.9.(수)까지","**2026.12.9.(수)까지**"),true).RecommendedDraft==expectedHousingDraft,"bold date markup normalized without changing deadline");
Assert(Reviewer.WithRecommendedDraft(socialDraftFinding,housingInquiry.Replace("2026.12.9.(수)","2027.1.15.(금)"),true).RecommendedDraft.Contains("2027. 1. 15.(금)까지"),"different date preserved, no hardcoded deadline");
Assert(ReviewHints.SocialInquiryBasis(housingInquiry,[socialCooperation]).Count==0&&ReviewHints.SocialInquiryBasis(housingInquiry,[socialInvestigation,socialCooperation with{Text="건강보험 관련 자료 협조를 요청"}]).Count==0,"missing or irrelevant official source cannot authorize new citation");
Assert(ReviewHints.SocialInquiryBasis(housingInquiry,[socialCooperation,socialInvestigation with{Text="제19조 조사할 수 있다."}]).Count==0,"missing cross-reference is not a verified chain");
Assert(ReviewHints.SocialInquiryBasis(housingInquiry,[socialCooperation,socialInvestigation with{Effective="29991231"}]).Count==0,"future-effective investigation law is not current");
var socialMissingDraft=Reviewer.WithRecommendedDraft(socialDraftFinding with{Sources=[socialCooperation]},housingInquiry,true);
Assert(socialMissingDraft.RecommendedDraft.Contains("적용 여부 확인 필요")&&!socialMissingDraft.RecommendedDraft.Contains("제19조")&&!socialMissingDraft.RecommendedDraft.Contains("제7조제4항"),"unverified basis omitted but wording-only draft retained");
Assert(ReviewHints.SocialInquiryDraft(housingInquiry+" 「건축법」 제1조",socialSources,out _)=="","additional unrelated original citation is never silently dropped");
Assert(Reviewer.WithRecommendedDraft(socialDraftFinding,housingInquiry,false).RecommendedDraft=="","no consent no draft");
await UpdateTests.Run();
CorrectionDiffTests.Run();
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

