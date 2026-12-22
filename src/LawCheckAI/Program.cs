using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Diagnostics;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
namespace LawCheckAI;
static class Program {
    [STAThread] static void Main(string[] args){
        bool startInTray=args.Any(a=>a.Equals("--tray",StringComparison.OrdinalIgnoreCase));
        using var mutex=new Mutex(true,"Local\\LawCheckAI",out bool first);
        if(!first){if(!startInTray)Forms.MessageBox.Show("LawCheck AI가 이미 실행 중입니다.");return;}
        Forms.Application.EnableVisualStyles();Forms.Application.SetCompatibleTextRenderingDefault(false);
        string? marker=null;
        int markerIndex=Array.IndexOf(args,"--update-ready");
        if(markerIndex>=0&&markerIndex+1<args.Length&&System.Text.RegularExpressions.Regex.IsMatch(args[markerIndex+1],@"\A[a-f0-9]{32}\z")){
            var dir=Path.Combine(Path.GetTempPath(),"LawCheckAI-update-"+args[markerIndex+1]);
            if(File.Exists(Path.Combine(dir,"update.go"))&&File.Exists(Path.Combine(dir,"update.ready")))marker=Path.Combine(dir,"update.started");
        }
        Forms.Application.Run(new MainWindow(startInTray,marker));
    }
}
public sealed class MainWindow:Forms.Form {
    readonly WebView2 web=new(){Dock=Forms.DockStyle.Fill};
    readonly Settings settings=Settings.Load();
    readonly Forms.NotifyIcon tray;
    readonly Forms.Timer timer=new(){Interval=900};
    string oc="", key=Environment.GetEnvironmentVariable("OPENAI_API_KEY")??"";
    bool ocSaved,ocLoadError;
    void LoadOc(){
        var loaded=OcStore.Load(Settings.Root);ocSaved=loaded.Saved;ocLoadError=loaded.Error;
        oc=loaded.Saved?loaded.Value:Environment.GetEnvironmentVariable("LAW_API_OC")??"";
    }
    void SaveOc(string input){
        var value=input.Trim();
        OcStore.Save(Settings.Root,value);LawApi.ClearDocumentCache();oc=value;ocSaved=true;ocLoadError=false;
    }
    void SendOcState(string message="")=>Send("ocState",new{hasOc=oc!="",ocSaved,ocLoadError,message});
    void SendSettings()=>Send("settings",new{settings,hasOc=oc!="",hasKey=key!="",ocSaved,ocLoadError});
    bool exit,ready,busy; bool captureBusy; string lastSeen="";
    CancellationTokenSource? cancellation;
    Forms.Form? popup;
    IntPtr sourceWindow=IntPtr.Zero,popupOrigin=IntPtr.Zero;
    int[] hotkeyIds=new int[3];
    int nextHotkeyId=100;
    string HotkeyName(int i)=>settings.Hotkeys[i];
    static readonly string[] HotkeyActions={"문단/선택","문서 전체","복사한 텍스트"};
    uint sourcePid;
    GuidelineEvidence[] lastGuidelineSources=[];
    string lastGuidelineRoot="";
    Finding? lastFinding;
    EditorStyle lastEditorStyle=EditorStyle.Empty;
    string lastSourceProcess="";
    string lastInsertStatus="아직 자동 붙여넣기를 실행하지 않았습니다.";
    string pasteStage="대기";
    InputGuard? activeInputGuard;
    void PasteLog(string stage,string detail=""){
        pasteStage=stage;
        try{
            Directory.CreateDirectory(Settings.Root);
            var path=Path.Combine(Settings.Root,"paste_debug.log");
            if(File.Exists(path)&&new FileInfo(path).Length>64*1024)File.Move(path,path+".previous",true);
            File.AppendAllText(path,DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")+" "+stage+" "+detail+Environment.NewLine);
        }catch{}
    }
    void ShowPasteStatus(){Send("pasteStatus",new{status=lastInsertStatus,stage=pasteStage});}
    void StartGuidelineStatus(){
        if(string.IsNullOrWhiteSpace(settings.GuidelineFolder))return;
        _=LoadGuidelineStatus(settings.GuidelineFolder);
    }
    async Task LoadGuidelineStatus(string folder){
        try{
            var info=await GuidelineIndex.Shared.StatusAsync(folder,CancellationToken.None);
            if(folder==settings.GuidelineFolder&&info!=null)Send("guidelineStoredStatus",info);
        }catch(InvalidOperationException ex){if(folder==settings.GuidelineFolder)Send("guidelineStoredError",ex.Message);}
        catch{if(folder==settings.GuidelineFolder)Send("guidelineStoredError","저장 색인을 읽지 못했습니다. 전체 다시 색인을 실행하세요.");}
    }
    record EditorWindow(IntPtr Handle,uint Pid,string Process);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    const int WM_HOTKEY=0x0312;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    bool startHidden;
    protected override bool ShowWithoutActivation=>startHidden;
    void ApplyAutoStart(){
        using var run=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if(run==null)throw new InvalidOperationException("Windows 시작 설정을 저장하지 못했습니다.");
        if(settings.AutoStart)run.SetValue("LawCheckAI","\""+Forms.Application.ExecutablePath+"\" --tray");
        else run.DeleteValue("LawCheckAI",false);
        settings.StartupPreferenceInitialized=true;
    }
    void LocalAiTool(bool repair,string? selected=null){
        string localModel=(selected??settings.LocalModel).Trim();
        if(!AiClient.IsLocalModelName(localModel)){Forms.MessageBox.Show("올바른 로컬 모델명을 선택하세요. cloud 모델은 사용할 수 없습니다.");return;}
        if(busy||captureBusy){Forms.MessageBox.Show("현재 검토가 끝난 후 사용하세요.");return;}
        var script=Path.Combine(AppContext.BaseDirectory,"Repair-LocalAI.ps1");
        if(!File.Exists(script)){Forms.MessageBox.Show("로컬 AI 복구 도구가 없습니다. 최신 통합 설치파일로 업데이트하세요.");return;}
        if(repair&&Forms.MessageBox.Show("Ollama 및 선택 모델 "+localModel+"을 확인하고, 없으면 다운로드합니다. 모델 크기에 따라 수 GB 이상의 저장 공간이 필요하며 사용자 계정의 로컬 전용 환경변수 설정(OLLAMA_NO_CLOUD=1, OLLAMA_HOST=127.0.0.1:11434)이 포함됩니다. 다른 Ollama 프로그램에도 영향을 줄 수 있습니다. 계속할까요?",
            "로컬 AI 설치 및 복구",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question)!=Forms.DialogResult.Yes)return;
        try{
            var exe=Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
            var info=new ProcessStartInfo(exe){UseShellExecute=true,WorkingDirectory=AppContext.BaseDirectory};
            foreach(var arg in new[]{"-NoLogo","-NoProfile","-ExecutionPolicy","RemoteSigned","-File",script,"-Interactive","-Model",localModel})info.ArgumentList.Add(arg);
            if(!repair)info.ArgumentList.Add("-StatusOnly");
            using var process=Process.Start(info);
        }catch{Forms.MessageBox.Show("로컬 AI 도구를 시작하지 못했습니다. Windows PowerShell 및 기관 보안 정책을 확인하세요.");}
    }
    readonly string? startupMarker;
    bool updating;
    static string UpdateLogPath=>Path.Combine(Settings.Root,"update_debug.log");
    static void UpdateLog(string stage){
        try{Directory.CreateDirectory(Settings.Root);if(File.Exists(UpdateLogPath)&&new FileInfo(UpdateLogPath).Length>128*1024)File.Move(UpdateLogPath,UpdateLogPath+".previous",true);
            File.AppendAllText(UpdateLogPath,DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")+" "+stage+Environment.NewLine);}catch{}
    }
    async void CheckUpdate(){
        if(updating||busy||captureBusy){Forms.MessageBox.Show("현재 작업이 끝난 후 다시 시도하세요.");return;}
        var helper=Path.Combine(AppContext.BaseDirectory,"Apply-Update.ps1");
        if(!File.Exists(helper)){Forms.MessageBox.Show("업데이트 도구가 없습니다. 최신 통합 설치 프로그램으로 업데이트하세요.");return;}
        updating=true;popup?.Hide();ShowWindow();
        try{
            var version=typeof(Program).Assembly.GetName().Version??new Version(0,5,8);
            using var dialog=new UpdateDialog(version);
            if(dialog.ShowDialog(this)!=Forms.DialogResult.OK||dialog.Result==null)return;
            var package=dialog.Result;
            var folder=Path.GetDirectoryName(package.Path)!;
            var copiedHelper=Path.Combine(folder,"Apply-Update.ps1");
            var readyFile=Path.Combine(folder,"update.ready");
            var goFile=Path.Combine(folder,"update.go");
            var abortFile=Path.Combine(folder,"update.abort");
            bool helperStarted=false;
            UpdateLog("업데이트 준비 "+version+" -> "+package.Version);
            try{
                // Run the helper from the verified staging directory, never from files the installer will replace.
                File.Copy(helper,copiedHelper,false);
                var ps=Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
                var info=new ProcessStartInfo(ps){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder};
                foreach(var arg in new[]{"-NoLogo","-NoProfile","-ExecutionPolicy","RemoteSigned","-File",copiedHelper,"-Installer",package.Path,"-ExpectedSha256",package.Sha256,"-ParentPid",Environment.ProcessId.ToString(),"-ExpectedVersion",package.Version.ToString()})info.ArgumentList.Add(arg);
                using var process=Process.Start(info);
                if(process==null)throw new InvalidOperationException("업데이트 준비 도구 실행 실패");
                helperStarted=true;
                var watch=Stopwatch.StartNew();
                Send("notice","업데이트 준비 확인 중…");
                while(!File.Exists(readyFile)&&!process.HasExited&&watch.Elapsed<TimeSpan.FromSeconds(25))await Task.Delay(100);
                if(process.HasExited||!File.Exists(readyFile))throw new InvalidOperationException("업데이트 준비 도구가 응답하지 않았습니다.");
                UpdateLog("설치 도구 준비 완료 · 기존 프로그램 종료");
                File.WriteAllText(goFile,"go");
            }catch(Exception ex){
                try{if(helperStarted)File.WriteAllText(abortFile,"abort");else{File.Delete(copiedHelper);UpdateClient.Discard(package);}}catch{}
                UpdateLog("준비 실패: "+ex.GetType().Name);
                Forms.MessageBox.Show("업데이트 준비에 실패하여 현재 버전을 유지합니다. 진단 탭의 업데이트 로그를 확인하거나 통합 설치파일을 직접 실행하세요.","LawCheck AI 업데이트 안내");return;
            }
            exit=true;Close();
        }finally{updating=false;}
    }
    public MainWindow(bool startInTray=false,string? updateMarker=null){
        startupMarker=updateMarker;
        startHidden=startInTray;
        if(startHidden){Opacity=0;ShowInTaskbar=false;}
        LoadOc();Text="LawCheck AI 0.5.11";Width=1100;Height=820;MinimumSize=new(800,600);StartPosition=Forms.FormStartPosition.CenterScreen;
        Controls.Add(web);
        tray=new(){Icon=System.Drawing.SystemIcons.Information,Visible=true,Text="LawCheck AI"};
        var menu=new Forms.ContextMenuStrip();menu.Items.Add("열기",null,(_,_)=>ShowWindow());menu.Items.Add("새 버전 확인 및 업데이트",null,(_,_)=>CheckUpdate());menu.Items.Add("Ollama 상태 확인 (저장 모델)",null,(_,_)=>LocalAiTool(false));menu.Items.Add("Ollama 설치 및 복구",null,(_,_)=>LocalAiTool(true));menu.Items.Add("단축키 등록 상태",null,(_,_)=>{ShowWindow();SendHotkeyStatus();});menu.Items.Add("최근 검토사항 박스 복사",null,(_,_)=>CopyRecentBox());menu.Items.Add("문자 테두리 박스 복사",null,(_,_)=>CopyRecentBox("text"));menu.Items.Add("Excel용 검토사항 복사",null,(_,_)=>CopyRecentBox("excel-html"));menu.Items.Add("최근 자동 붙여넣기 상태",null,(_,_)=>Forms.MessageBox.Show(lastInsertStatus,"LawCheck AI · 자동 붙여넣기 상태",Forms.MessageBoxButtons.OK,Forms.MessageBoxIcon.Information));menu.Items.Add("검증 취소",null,(_,_)=>cancellation?.Cancel());menu.Items.Add("종료",null,(_,_)=>{if(updating)return;exit=true;Close();});tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>ShowWindow();
        Shown+=async (_,_)=>{
            try{ApplyAutoStart();settings.Save();}
            catch{tray.ShowBalloonTip(4000,"LawCheck AI","Windows 시작 설정을 저장하지 못했습니다. 환경설정에서 다시 저장하세요.",Forms.ToolTipIcon.Warning);}
            await Init();
            if(startHidden&&!IsDisposed)Hide();
        };
        FormClosing+=(_,e)=>{if(updating&&!exit&&e.CloseReason==Forms.CloseReason.UserClosing){e.Cancel=true;return;}if(!exit&&settings.Tray&&e.CloseReason==Forms.CloseReason.UserClosing){e.Cancel=true;Hide();}else{timer.Stop();tray.Visible=false;tray.Dispose();cancellation?.Cancel();activeInputGuard?.Dispose();}};
        timer.Tick+=async (_,_)=>await Watch();
    }
    int RegisterShortcut(HotkeySpec spec){
        // Allocate distinct IDs so the old registrations can remain live until commit.
        if(nextHotkeyId>0xBFFF)nextHotkeyId=100;
        while(hotkeyIds.Contains(nextHotkeyId))nextHotkeyId++;
        int id=nextHotkeyId++;
        return RegisterHotKey(Handle,id,spec.Modifiers,spec.Key)?id:0;
    }
    void RegisterShortcuts(){
        var specs=HotkeySpec.ParseSet(settings.Hotkeys);
        for(int i=0;i<3;i++)if(hotkeyIds[i]==0)hotkeyIds[i]=RegisterShortcut(specs[i]);
    }
    void SendHotkeyStatus(){
        Send("hotkeys",settings.Hotkeys.Select((name,i)=>new{key=name,action=HotkeyActions[i],registered=hotkeyIds[i]!=0}).ToArray());
    }
    void ChangeHotkeys(string[] names,bool autoReview,string output,bool selectionInsert,string boxFormat,bool styleAuto,string widthMode,int widthMm,bool keepTogether){
        if(busy||captureBusy)throw new InvalidOperationException("현재 작업이 끝난 후 단축키를 변경하세요.");
        var specs=HotkeySpec.ParseSet(names);
        var oldNames=settings.Hotkeys;var oldIds=hotkeyIds;var proposed=new int[3];
        var oldAuto=settings.ExternalAutoReview;var oldOutput=settings.ExternalOutput;var oldSelection=settings.ExternalSelectionInsert;var oldBoxFormat=settings.ExternalBoxFormat;var oldStyleAuto=settings.ExternalStyleAuto;var oldWidthMode=settings.ExternalWidthMode;var oldWidthMm=settings.ExternalWidthMm;var oldKeep=settings.ExternalKeepTogether;
        var added=new System.Collections.Generic.List<int>();
        try{
            for(int i=0;i<3;i++){
                int old=Array.IndexOf(oldNames,names[i]);
                if(old>=0&&oldIds[old]!=0)proposed[i]=oldIds[old];
                else{
                    int id=RegisterShortcut(specs[i]);
                    if(id==0)throw new InvalidOperationException(names[i]+" 등록 실패. 다른 프로그램이 사용 중이거나 Windows에서 예약된 조합입니다.");
                    proposed[i]=id;added.Add(id);
                }
            }
            settings.Hotkeys=names;settings.ExternalAutoReview=autoReview;settings.ExternalOutput=ExternalReview.SafeOutput(output);settings.ExternalSelectionInsert=selectionInsert;settings.ExternalBoxFormat=ReviewBox.SafeFormat(boxFormat);settings.ExternalStyleAuto=styleAuto;settings.ExternalWidthMode=EditorStyle.SafeWidthMode(widthMode);settings.ExternalWidthMm=EditorStyle.SafeWidthMm(widthMm);settings.ExternalKeepTogether=keepTogether;
            try{settings.Save();}catch{settings.Hotkeys=oldNames;settings.ExternalAutoReview=oldAuto;settings.ExternalOutput=oldOutput;settings.ExternalSelectionInsert=oldSelection;settings.ExternalBoxFormat=oldBoxFormat;settings.ExternalStyleAuto=oldStyleAuto;settings.ExternalWidthMode=oldWidthMode;settings.ExternalWidthMm=oldWidthMm;settings.ExternalKeepTogether=oldKeep;throw;}
        }catch{
            foreach(int id in added)UnregisterHotKey(Handle,id);
            throw;
        }
        hotkeyIds=proposed;
        foreach(int id in oldIds)if(id!=0&&!proposed.Contains(id))UnregisterHotKey(Handle,id);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);RegisterShortcuts();}
    protected override void OnHandleDestroyed(EventArgs e){
        foreach(int id in hotkeyIds)if(id!=0)UnregisterHotKey(Handle,id);
        hotkeyIds=new int[3];
        base.OnHandleDestroyed(e);
    }
    protected override void WndProc(ref Forms.Message m){
        if(m.Msg==WM_HOTKEY){
            int index=Array.IndexOf(hotkeyIds,m.WParam.ToInt32());
            if(index>=0&&m.WParam.ToInt32()!=0)_ = CaptureHotkey(index==1,index==2);
            return;
        }
        base.WndProc(ref m);
    }
    async Task Init(){
        try{
            Directory.CreateDirectory(Settings.Root);
            var env=await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(userDataFolder:Path.Combine(Settings.Root,"webview"));
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.Settings.AreDevToolsEnabled=false;
            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled=false;
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("lawcheck.local",Path.Combine(AppContext.BaseDirectory,"www"),Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.NavigationStarting+=(_,e)=>{if(!e.Uri.StartsWith("https://lawcheck.local/",StringComparison.Ordinal))e.Cancel=true;};
            web.CoreWebView2.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.CoreWebView2.WebMessageReceived+=async (_,e)=>{if(e.Source.StartsWith("https://lawcheck.local/",StringComparison.Ordinal))await Receive(e.WebMessageAsJson);};
            web.CoreWebView2.Navigate("https://lawcheck.local/index.html");
        }catch(Exception ex){Forms.MessageBox.Show("WebView2 초기화 실패. WebView2 Runtime 설치 확인: "+ex.Message);exit=true;Close();}
    }
    void Send(string type,object data){if(ready&&!IsDisposed)web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{type,data},Json));}
    void SendFinding(Finding finding){
        lastFinding=finding;
        lastGuidelineSources=finding.Guidelines?.ToArray()??[];
        lastGuidelineRoot=settings.GuidelineFolder;
        Send("result",finding);
    }
    ReviewBoxData PutReviewBox(Finding finding,bool leadingNewline,string? formatOverride=null){
        string requested=ReviewBox.SafeFormat(formatOverride=="excel-html"?settings.ExternalBoxFormat:formatOverride??settings.ExternalBoxFormat);
        string format=formatOverride=="excel-html"?"excel-html":EditorStyle.OutputFormat(lastSourceProcess,requested);
        var style=(settings.ExternalStyleAuto?lastEditorStyle:EditorStyle.Empty).ForWidth(settings.ExternalWidthMode,settings.ExternalWidthMm);
        var box=ReviewBox.Create(finding,leadingNewline,style,requested=="rtf-basic",requested!="rtf-color",settings.ExternalKeepTogether);
        var data=new Forms.DataObject();
        data.SetData(Forms.DataFormats.UnicodeText,true,box.PlainText);
        // HWP selected HTML in 0.2.7 but discarded the table border.
        // Text mode deliberately offers NO HTML/RTF, so the visible frame glyphs cannot be skipped.
        if(format is "rtf-mono" or "rtf-color" or "rtf-basic")data.SetData(Forms.DataFormats.Rtf,false,box.ClipboardRtf);
        else if(format=="excel-html")data.SetData(Forms.DataFormats.Html,false,box.ClipboardHtml);
        Forms.Clipboard.SetDataObject(data,true,3,80);
        return box;
    }
    void CopyRecentBox(string? formatOverride=null){
        try{
            if(busy||captureBusy||lastFinding==null)throw new InvalidOperationException("완료된 검토 결과가 없습니다.");
            PutReviewBox(lastFinding,false,formatOverride);
            string message=formatOverride=="excel-html"||lastSourceProcess.Equals("EXCEL",StringComparison.OrdinalIgnoreCase)?"Excel용 검토사항을 복사했습니다. 기존 데이터가 없는 빈 셀 영역에 붙여넣으세요.":"검토사항 박스를 복사했습니다. 원문 아래에 커서를 놓고 Ctrl+V를 누르세요.";
            Send("notice",message);
            tray.ShowBalloonTip(3500,"LawCheck AI",message,Forms.ToolTipIcon.Info);
        }catch(Exception ex){
            Send("notice",ex.Message);tray.ShowBalloonTip(3000,"LawCheck AI",ex.Message,Forms.ToolTipIcon.Warning);
        }
    }
    void ShowWindow(){startHidden=false;Opacity=1;ShowInTaskbar=true;Show();WindowState=Forms.FormWindowState.Normal;Activate();}
    static string S(JsonElement j,string n)=>j.TryGetProperty(n,out var a)&&a.ValueKind==JsonValueKind.String?a.GetString()??"":"";
    static bool B(JsonElement j,string n)=>j.TryGetProperty(n,out var a)&&a.ValueKind==JsonValueKind.True;
    static bool FoldersOverlap(string a,string b){
        string x=Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
        string y=Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
        return x.StartsWith(y,StringComparison.OrdinalIgnoreCase)||y.StartsWith(x,StringComparison.OrdinalIgnoreCase);
    }
    async Task Receive(string raw){
        string type="";try {
            using var j=JsonDocument.Parse(raw);var p=j.RootElement;type=S(p,"type");
            if(updating)return;
            switch(type){
                case "checkUpdate":CheckUpdate();break;
                case "lawApiDiagnosis":
                    try{
                        using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(80))){
                            Send("lawApiDiagnosisResult",await new LawApi(oc).Diagnose(timeout.Token));
                        }
                    }catch(OperationCanceledException){Send("lawApiDiagnosisResult","법제처 진단 시간 초과");}
                    catch(InvalidOperationException ex){Send("lawApiDiagnosisResult",ex.Message);}
                    catch(Exception){Send("lawApiDiagnosisResult","법제처 진단 중 예상치 못한 오류가 발생했습니다.");}
                    break;
                case "lawIpHistory":
                    Process.Start(new ProcessStartInfo("https://open.law.go.kr/LSO/lab/ipErrorCheck.do"){UseShellExecute=true});break;
                case "reviewDiagnostics":
                    Send("reviewDiagnosticsResult",lastFinding==null?"아직 검토 결과가 없습니다.":lastFinding.Warnings.Count==0?"최근 검토의 진단 경고 없음":string.Join("\n",lastFinding.Warnings));break;
                case "openUpdateLog":
                    if(File.Exists(UpdateLogPath))Process.Start(new ProcessStartInfo(UpdateLogPath){UseShellExecute=true});
                    else Send("notice","아직 업데이트 진단 로그가 없습니다.");break;
                case "ready":ready=true;SendSettings();timer.Start();SendHotkeyStatus();StartGuidelineStatus();ShowPasteStatus();
                    if(startupMarker!=null)try{File.WriteAllText(startupMarker,Environment.ProcessId.ToString());UpdateLog("새 버전 WebView 화면 준비 완료");}catch{UpdateLog("새 버전 준비 신호 기록 실패");}
                    break;
                case "retryHotkeys":RegisterShortcuts();SendHotkeyStatus();break;
                case "pasteStatus":ShowPasteStatus();break;
                case "saveOc":
                    if(busy||captureBusy){SendOcState("검증이 끝난 후 저장하세요.");break;}
                    try{SaveOc(S(p,"oc"));SendOcState("OC 인증값을 암호화하여 저장했습니다. 재실행해도 유지됩니다.");}
                    catch{SendOcState("OC 저장 실패. 인증값과 Windows 계정 저장 권한을 확인하세요. 기존 값은 유지됩니다.");}
                    break;
                case "clearOc":
                    if(busy||captureBusy){SendOcState("검증이 끝난 후 삭제하세요.");break;}
                    if(Forms.MessageBox.Show(this,"저장된 법제처 OC 인증값을 삭제할까요?","OC 삭제",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question)!=Forms.DialogResult.Yes){SendOcState("삭제 취소");break;}
                    try{OcStore.Clear(Settings.Root);LawApi.ClearDocumentCache();LoadOc();SendOcState(oc==""?"저장된 OC 인증값을 삭제했습니다.":"저장된 OC를 삭제했습니다. LAW_API_OC 환경변수는 계속 사용합니다.");}
                    catch{SendOcState("OC 삭제 실패. 파일 접근 권한을 확인하세요.");}
                    break;
                case "chooseWritingFolder":
                    if(busy||captureBusy)throw new InvalidOperationException("현재 작업을 마친 후 폴더를 선택하세요.");
                    using(var writingDialog=new Forms.FolderBrowserDialog{Description="공문 교정 전용 공개 참고자료 폴더",SelectedPath=settings.WritingReferenceFolder,ShowNewFolderButton=false}){
                        if(writingDialog.ShowDialog(this)==Forms.DialogResult.OK)Send("writingFolder",writingDialog.SelectedPath);
                    }break;
                case "writingStatus":
                    if(string.IsNullOrWhiteSpace(settings.WritingReferenceFolder)){Send("writingIndexMessage","참고자료 미지정 · 기본 교정 규칙 사용");break;}
                    try{var wi=await WritingReference.Shared.StatusAsync(settings.WritingReferenceFolder,CancellationToken.None);if(wi!=null)Send("writingIndex",wi);else Send("writingIndexMessage","저장 색인 없음");}
                    catch{Send("writingIndexMessage","공문 참고자료 색인을 읽지 못했습니다. 전체 다시 색인하세요.");}break;
                case "buildWriting":
                    if(busy||captureBusy){Send("writingIndexMessage","현재 작업을 마친 후 실행하세요.");break;}
                    busy=true;cancellation=new();Send("busy",true);
                    try{
                        string writingFolder=GuidelineIndex.ValidateRoot(S(p,"folder"));
                        if(!string.IsNullOrWhiteSpace(settings.GuidelineFolder)&&FoldersOverlap(writingFolder,settings.GuidelineFolder))throw new InvalidOperationException("업무 지침 폴더와 겹치지 않는 별도 폴더를 지정하세요.");
                        var writingInfo=await WritingReference.Shared.BuildAsync(writingFolder,B(p,"force"),cancellation.Token);
                        var oldWriting=settings.WritingReferenceFolder;settings.WritingReferenceFolder=writingFolder;
                        try{settings.Save();}catch{settings.WritingReferenceFolder=oldWriting;throw;}
                        Send("writingFolderSaved",writingFolder);Send("writingIndex",writingInfo);
                    }catch(OperationCanceledException){Send("writingIndexMessage","색인 취소");}
                    catch(Exception ex){Send("writingIndexMessage",ex is InvalidOperationException?ex.Message:"참고자료 색인 실패. 폴더 접근 권한을 확인하세요.");}
                    finally{busy=false;cancellation.Dispose();cancellation=null;Send("busy",false);}
                    break;
                case "clearWriting":
                    if(busy||captureBusy)break;
                    var oldWritingFolder=settings.WritingReferenceFolder;settings.WritingReferenceFolder="";
                    try{settings.Save();}catch{settings.WritingReferenceFolder=oldWritingFolder;throw;}
                    Send("writingFolderSaved","");Send("writingIndexMessage","참고자료 연결 해제 · 기본 규칙 사용");break;
                case "saveProofreading":
                    if(busy||captureBusy)break;
                    try{
                        string rules=S(p,"rules");int ruleCount=Proofreading.ParseUser(rules).Length;
                        var oldRules=settings.UserProofreadRules;var oldAi=settings.ProofreadAi;
                        settings.UserProofreadRules=rules;settings.ProofreadAi=B(p,"ai");
                        try{settings.Save();}catch{settings.UserProofreadRules=oldRules;settings.ProofreadAi=oldAi;throw;}
                        Send("proofreadingSaved",$"저장 완료 · 기본 규칙 {Proofreading.BuiltInCount}개 · 사용자 권장 표현 {ruleCount}개");
                    }catch(InvalidOperationException ex){Send("proofreadingSaved",ex.Message);}catch{Send("proofreadingSaved","설정을 저장하지 못했습니다.");}break;
                case "openWritingFolder":
                    if(!string.IsNullOrWhiteSpace(settings.WritingReferenceFolder)){
                        var safeFolder=GuidelineIndex.ValidateRoot(settings.WritingReferenceFolder);
                        Process.Start(new ProcessStartInfo(safeFolder){UseShellExecute=true});
                    }break;
                case "chooseGuidelineFolder":
                    if(busy||captureBusy)throw new InvalidOperationException("현재 작업을 마친 후 지침 폴더를 선택하세요.");
                    using(var dialog=new Forms.FolderBrowserDialog{Description="업무 참고 지침 전용 폴더 선택",SelectedPath=settings.GuidelineFolder,ShowNewFolderButton=false}){
                        if(dialog.ShowDialog(this)==Forms.DialogResult.OK)Send("guidelineFolder",dialog.SelectedPath);
                    }break;
                case "buildGuidelines":
                    if(busy||captureBusy){Send("guidelineIndexError","현재 작업이 끝난 후 다시 시도하세요.");break;}
                    busy=true;cancellation=new();Send("busy",true);
                    try{
                        string folder=GuidelineIndex.ValidateRoot(S(p,"folder"));
                        if(!string.IsNullOrWhiteSpace(settings.WritingReferenceFolder)&&FoldersOverlap(folder,settings.WritingReferenceFolder))throw new InvalidOperationException("공문 참고자료 폴더와 겹치지 않는 업무 지침 폴더를 지정하세요.");
                        var info=await GuidelineIndex.Shared.BuildAsync(folder,B(p,"force"),cancellation.Token);
                        var previous=settings.GuidelineFolder;settings.GuidelineFolder=folder;
                        try{settings.Save();}catch{settings.GuidelineFolder=previous;throw;}
                        lastGuidelineSources=[];lastGuidelineRoot="";
                        Send("guidelineFolderSaved",folder);Send("guidelineIndex",info);
                    }catch(OperationCanceledException){Send("guidelineIndexError","색인 작업 취소");}
                    catch(Exception ex){Send("guidelineIndexError",ex is InvalidOperationException?ex.Message:"지침 폴더를 읽거나 저장하지 못했습니다. 접근 권한을 확인하세요.");}
                    finally{busy=false;cancellation.Dispose();cancellation=null;Send("busy",false);}
                    break;
                case "openPasteLog":
                    var log=Path.Combine(Settings.Root,"paste_debug.log");if(File.Exists(log))Process.Start(new ProcessStartInfo(log){UseShellExecute=true});else Send("notice","아직 붙여넣기 진단 로그가 없습니다.");break;
                case "openGuideline":
                    var evidence=lastGuidelineSources.FirstOrDefault(g=>g.Id==S(p,"id"));
                    var path=evidence==null||lastGuidelineRoot!=settings.GuidelineFolder?null:GuidelineIndex.ResolveFile(lastGuidelineRoot,evidence);
                    if(path==null){Send("notice","지침 파일이 변경되었거나 현재 결과와 일치하지 않습니다. 다시 검토하세요.");break;}
                    Process.Start(new ProcessStartInfo(path){UseShellExecute=true});break;
                case "saveHotkeys":
                    try{
                        ChangeHotkeys(new[]{S(p,"paragraph"),S(p,"whole"),S(p,"clipboard")},B(p,"externalAutoReview"),S(p,"externalOutput"),B(p,"externalSelectionInsert"),S(p,"externalBoxFormat"),!p.TryGetProperty("externalStyleAuto",out var styleAutoProp)||styleAutoProp.ValueKind==JsonValueKind.True,S(p,"externalWidthMode"),p.TryGetProperty("externalWidthMm",out var widthProp)&&widthProp.TryGetInt32(out int mm)?mm:170,!p.TryGetProperty("externalKeepTogether",out var keepProp)||keepProp.ValueKind==JsonValueKind.True);
                        Send("externalOptions",new{settings.ExternalAutoReview,settings.ExternalOutput,settings.ExternalSelectionInsert,settings.ExternalBoxFormat,settings.ExternalStyleAuto,settings.ExternalWidthMode,settings.ExternalWidthMm,settings.ExternalKeepTogether});
                        Send("hotkeySave",new{ok=true,message="단축키와 검증 방식 저장 완료. 즉시 적용됩니다."});
                    }catch(Exception ex){Send("hotkeySave",new{ok=false,message=ex.Message+" 기존 단축키를 유지합니다."});}
                    SendHotkeyStatus();break;
                case "importClipboard":
                    if(busy||captureBusy)return;
                    var imported=Forms.Clipboard.ContainsText()?Forms.Clipboard.GetText():"";
                    if(string.IsNullOrWhiteSpace(imported)){Send("notice","복사한 텍스트가 없습니다. 문단을 선택하고 Ctrl+C를 누르세요.");break;}
                    // Explicit import inside LawCheck AI; no foreground editor or source is inferred.
                    var manual=BuildCapture(imported,false,new EditorWindow(IntPtr.Zero,0,"수동 복사"),"직접 가져오기");
                    sourceWindow=IntPtr.Zero;sourcePid=0;lastSourceProcess="";lastEditorStyle=EditorStyle.Empty;Send("capture",manual with{CanReturn=false});break;
                case "rememberReviewMode":
                    // Store only mode/scope, never a query, document or clipboard.
                    if(!busy&&!captureBusy){
                        settings.DefaultCommand=Settings.SafeDefaultCommand(S(p,"command"));
                        settings.DefaultReviewScope=Settings.SafeReviewScope(S(p,"scope"));
                        settings.Save();
                        Send("reviewModeSaved",new{command=settings.DefaultCommand,scope=settings.DefaultReviewScope});
                    }
                    break;
                case "settings":
                    if(busy||captureBusy)throw new InvalidOperationException("검증이 끝난 후 설정을 변경하세요.");
                    string selectedModel=S(p,"localModel").Trim();
                    if(selectedModel=="")selectedModel="qwen2.5:7b";
                    if(!AiClient.IsLocalModelName(selectedModel)){Send("localTest","올바른 로컬 모델명을 입력하세요. cloud 모델은 허용하지 않습니다.");break;}
                    if(!string.IsNullOrWhiteSpace(S(p,"oc"))){
                        try{SaveOc(S(p,"oc"));}catch{SendOcState("OC 저장 실패. 기존 값을 유지합니다.");Send("notice","OC 인증값 저장 실패. Windows 계정 저장 권한을 확인하세요.");break;}
                    }
                    settings.AiMode=Settings.SafeMode(S(p,"aiMode"));
                    settings.LocalModel=selectedModel;
                    settings.Model=S(p,"model");if(settings.Model=="")settings.Model="gpt-4o-mini";
                    settings.Jurisdiction=S(p,"jurisdiction");settings.Format=S(p,"format");settings.Tray=B(p,"tray");settings.ExternalSuggestions=B(p,"externalSuggestions");settings.ExternalCopyFallback=B(p,"externalCopyFallback");settings.AllowedApps=S(p,"allowedApps");settings.AutoStart=B(p,"autoStart");
                    if(p.TryGetProperty("defaultCommand",out _))settings.DefaultCommand=Settings.SafeDefaultCommand(S(p,"defaultCommand"));
                    if(p.TryGetProperty("defaultReviewScope",out _))settings.DefaultReviewScope=Settings.SafeReviewScope(S(p,"defaultReviewScope"));
                    if(S(p,"key")!="")key=S(p,"key");
                    settings.StartupPreferenceInitialized=true;settings.Save();
                    try{ApplyAutoStart();}
                    catch{SendSettings();Send("notice","일반 설정은 저장했으나 Windows 자동 시작 등록에 실패했습니다. 다시 저장하여 재시도하세요.");break;}
                    SendSettings();Send("notice","설정 저장 완료. OC 인증값은 별도 암호화 저장되며 OpenAI 키는 메모리에만 유지됩니다.");break;
                case "localAiStatus":LocalAiTool(false,S(p,"localModel"));break;
                case "localAiRepair":LocalAiTool(true,S(p,"localModel"));break;
                case "listLocalModels":
                    using(var listTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(8))){
                        try{
                            var models=await new AiClient(new Settings(),"").ListLocalModels(listTimeout.Token);
                            Send("localModels",new{models,error=""});
                        }catch(OperationCanceledException){Send("localModels",new{models=Array.Empty<LocalModelInfo>(),error="Ollama 연결 시간이 초과되었습니다."});}
                        catch(Exception ex){Send("localModels",new{models=Array.Empty<LocalModelInfo>(),error=ex is InvalidOperationException?ex.Message:"Ollama 모델 목록을 확인하지 못했습니다."});}
                    }break;
                case "testLocal":
                    using(var localTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(12))){
                        try{
                            var checkSettings=new Settings{AiMode="local",LocalModel=S(p,"localModel").Trim()};
                            Send("localTest",await new AiClient(checkSettings,"").TestLocal(localTimeout.Token));
                        }catch(OperationCanceledException){Send("localTest","Ollama 연결 시간 초과. 서버 실행 상태를 확인하세요.");}
                        catch(Exception ex){Send("localTest",ex is InvalidOperationException?ex.Message:"Ollama 응답을 확인하지 못했습니다.");}
                    }break;
                case "openChatGPT":
                    Process.Start(new ProcessStartInfo("https://chatgpt.com/"){UseShellExecute=true});break;
                case "openOllama":
                    Process.Start(new ProcessStartInfo("https://ollama.com/download/windows"){UseShellExecute=true});break;
                case "cancel":cancellation?.Cancel();break;
                case "copyReviewBox":CopyRecentBox();break;
                case "copyReviewTextBox":CopyRecentBox("text");break;
                case "copyReturn":
                    var resultText=S(p,"text");if(resultText=="")break;
                    Forms.Clipboard.SetText(resultText);
                    goto case "returnEditor";
                case "returnEditor":
                    if(sourceWindow!=IntPtr.Zero&&IsWindow(sourceWindow)){
                        GetWindowThreadProcessId(sourceWindow,out uint currentPid);
                        if(currentPid==sourcePid){Hide();if(!SetForegroundWindow(sourceWindow))tray.ShowBalloonTip(2000,"LawCheck AI","원래 문서가 전면에 나타나지 않으면 Alt+Tab을 눌러 주세요.",Forms.ToolTipIcon.Info);break;}
                    }
                    Send("notice","원래 프로그램 창이 닫혔습니다. 직접 전환하세요.");break;
                case "copy":var txt=S(p,"text");if(txt!="")Forms.Clipboard.SetText(txt);Send("notice","클립보드에 복사했습니다.");break;
                case "open":
                    if(Uri.TryCreate(S(p,"url"),UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host=="www.law.go.kr")Process.Start(new ProcessStartInfo(u.AbsoluteUri){UseShellExecute=true});break;
                case "search":
                    if(oc=="")throw new InvalidOperationException("법제처 OC 설정이 필요합니다.");
                    var q=S(p,"query");if(q.Length<2||q.Length>80||Commands.Sensitive(q))return;
                    var api=new LawApi(oc);
                    var hits=await api.Search(q,q.EndsWith("조례")?"ordin":"eflaw",CancellationToken.None);
                    if(hits.Count==0&&!q.EndsWith("조례"))hits=await api.Search(q,"ordin",CancellationToken.None);
                    Send("hits",new{query=q,hits=hits.Take(10)});break;
                case "articles":
                    var a=new LawApi(oc);var c=Commands.Cite(S(p,"query"))??throw new InvalidOperationException("법령명을 입력하세요.");
                    var hit=await a.Resolve(c,settings.Jurisdiction,CancellationToken.None);
                    var articles=await a.Get(hit,c,CancellationToken.None);
                    Send("articles",new{query=S(p,"query"),items=articles.Take(80).Select(x=>x.Label)});break;
                case "review":
                    if(busy)return;lastFinding=null;busy=true;cancellation=new();Send("busy",true);
                    try{
                        var command=S(p,"command");var document=S(p,"document");
                        bool full=command.StartsWith("쳇전문_",StringComparison.Ordinal)||command==""&&settings.DefaultReviewScope=="document";
                        var inline=InlineCommands.Split(document,full,settings.DefaultCommand);
                        if(inline.HasMarker){command=inline.Command;document=inline.Text;}
                        else if(string.IsNullOrWhiteSpace(command))command=inline.Command;
                        var result=await new Reviewer(settings,oc,key).Run(command,document,B(p,"consent"),cancellation.Token,stage=>Send("progress",stage));SendFinding(result);
                    }
                    finally{busy=false;cancellation.Dispose();cancellation=null;Send("busy",false);}break;
            }
        }catch(OperationCanceledException){Send(type=="review"?"cancelled":"notice","검증을 취소했습니다.");}catch(Exception ex){Send(type=="review"?"error":"notice",ex.Message);}
    }
    sealed class CaptureRejectedException(string message):InvalidOperationException(message){}
    record CapturedDocument(string Text,string Command,int X,int Y,string Process,string Method,string Notice="",bool HasMarker=false,bool CanReturn=true,string RawText="",string AnchorDocument="",string AnchorPrefix="",string AnchorRuntime="",EditorStyle? Style=null);
    EditorWindow? ForegroundEditor(){
        var handle=GetForegroundWindow();if(handle==IntPtr.Zero)return null;
        GetWindowThreadProcessId(handle,out uint pid);
        if(pid==0||pid==(uint)Environment.ProcessId)return null;
        try{
            using var process=Process.GetProcessById((int)pid);
            if(!settings.AllowedApps.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Contains(process.ProcessName,StringComparer.OrdinalIgnoreCase))return null;
            return new(handle,pid,process.ProcessName);
        }catch{return null;}
    }
    bool IsSameEditor(EditorWindow editor)=>GetForegroundWindow()==editor.Handle&&ForegroundEditor()?.Pid==editor.Pid;
    bool PasswordFocused(EditorWindow editor){
        try{var el=AutomationElement.FocusedElement;return el!=null&&el.Current.ProcessId==(int)editor.Pid&&el.Current.IsPassword;}
        catch{return true;}
    }
    async Task<bool> SafePasswordCheck(EditorWindow editor){try{return await Task.Run(()=>PasswordFocused(editor)).WaitAsync(TimeSpan.FromMilliseconds(700));}catch{return true;}}
    CapturedDocument BuildCapture(string text,bool full,EditorWindow editor,string method,string notice=""){
        if(text.Length>30000)throw new CaptureRejectedException("가져온 텍스트가 30,000자를 초과합니다. 나누어 검증하세요.");
        if(Commands.Sensitive(text))throw new CaptureRejectedException("개인정보로 추정되는 문자열이 있어 문서를 가져오지 않았습니다.");
        var parsed=InlineCommands.Split(text,full,settings.DefaultCommand);var pt=Forms.Cursor.Position;
        return new(parsed.Text,parsed.Command,pt.X,pt.Y,editor.Process,method,notice,parsed.HasMarker,RawText:text);
    }
    static EditorStyle ReadRangeStyle(TextPatternRange range){
        object? Read(AutomationTextAttribute attribute){try{return range.GetAttributeValue(attribute);}catch{return null;}}
        var points=Read(TextPattern.FontSizeAttribute) is double n&&n>=6&&n<=32?n:(double?)null;
        var font=Read(TextPattern.FontNameAttribute) as string;
        var fg=Read(TextPattern.ForegroundColorAttribute) is int f?EditorStyle.FromColorRef(f):null;
        var bg=Read(TextPattern.BackgroundColorAttribute) is int b?EditorStyle.FromColorRef(b):null;
        return new(points,font,fg,bg);
    }
    EditorStyle ReadClipboardStyle(){
        if(!settings.ExternalStyleAuto)return EditorStyle.Empty;
        try{
            var data=Forms.Clipboard.GetDataObject();
            string? ReadFormat(string format){try{return data?.GetData(format,false) as string;}catch{return null;}}
            var rtf=EditorStyle.FromRtf(ReadFormat(Forms.DataFormats.Rtf));
            return rtf.Merge(EditorStyle.FromHtml(ReadFormat(Forms.DataFormats.Html)));
        }catch{return EditorStyle.Empty;}
    }
    CapturedDocument? ReadFocused(EditorWindow editor,bool full,bool automatic){
        if(!IsSameEditor(editor))return null;
        var el=AutomationElement.FocusedElement;
        if(el==null||el.Current.ProcessId!=(int)editor.Pid||el.Current.IsPassword)return null;
        if(!el.TryGetCurrentPattern(TextPattern.Pattern,out var p)||p is not TextPattern t)return null;
        var sel=t.GetSelection();if(sel.Length==0)return null;
        var r=sel[0].Clone();
        if(r.GetText(1)==""||automatic)r.ExpandToEnclosingUnit(TextUnit.Paragraph);
        var paragraph=r.GetText(30001);if(paragraph.Length>30000||string.IsNullOrWhiteSpace(paragraph))return null;
        var parsed=InlineCommands.Split(paragraph,full,settings.DefaultCommand);
        if(automatic&&!parsed.HasMarker)return null;
        if(!IsSameEditor(editor))return null;
        if(parsed.WantsFull){
            var all=t.DocumentRange.GetText(30001);
            if(all.Length>30000)return null;
            var body=InlineCommands.RemoveFromDocument(all,parsed.Marker);
            if(Commands.Sensitive(body+" "+parsed.Command))throw new CaptureRejectedException("개인정보로 추정되는 문자열이 있어 문서를 가져오지 않았습니다.");
            var pt=Forms.Cursor.Position;
            return new(body,parsed.Command,pt.X,pt.Y,editor.Process,"UI Automation (전체 범위)","편집기에서 제공한 범위입니다. 전체 문서가 정확히 들어왔는지 확인하세요.",parsed.HasMarker);
        }
        var captured=BuildCapture(paragraph,full,editor,"UI Automation (문단/선택)") with{Style=settings.ExternalStyleAuto?ReadRangeStyle(r):EditorStyle.Empty};
        // Anchor only a complete paragraph. A partial block may be reviewed but is never auto-inserted by UIA.
        if(!automatic&&settings.ExternalOutput=="insert"&&ExternalReview.CanBackground(settings)){
            try{
                var para=sel[0].Clone();para.ExpandToEnclosingUnit(TextUnit.Paragraph);
                var raw=para.GetText(30001);
                var entire=t.DocumentRange.GetText(30001);
                var prefix=t.DocumentRange.Clone();prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End,para,TextPatternRangeEndpoint.Start);
                var before=prefix.GetText(30001);
                if(ExternalReview.SameSingleParagraph(raw,paragraph)&&entire.Length<=30000&&before.Length<=30000)
                    captured=captured with{AnchorDocument=Fingerprint(entire),AnchorPrefix=Fingerprint(before),AnchorRuntime=string.Join(",",el.GetRuntimeId())};
            }catch{}
        }
        return captured;
    }
    static bool KeyDown(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
    bool ShortcutKeysDown()=>KeyDown(0x11)||KeyDown(0x10)||KeyDown(0x12)||HotkeySpec.ParseSet(settings.Hotkeys).Any(x=>KeyDown((int)x.Key));
    async Task<CapturedDocument?> CopySelection(EditorWindow editor,bool full,bool readStyle=true,Action? onConfirmedBlank=null){
        // Only on an explicit external hotkey, never in Watch. Do not copy password controls or browsers.
        if(!settings.ExternalCopyFallback||!new[]{"Hwp","Hwp.exe","Hanword","WINWORD","EXCEL","notepad","wordpad"}.Contains(editor.Process,StringComparer.OrdinalIgnoreCase)){PasteLog("선택 복사 중단","복사 허용 설정 또는 편집기 미지원");return null;}
        if(!IsSameEditor(editor)||!GuardUnchanged()){PasteLog("선택 복사 중단","포커스 또는 입력 변경");return null;}
        if(await SafePasswordCheck(editor)||!GuardUnchanged()){PasteLog("선택 복사 중단","보안 또는 입력 상태 확인 실패");return null;}
        for(int i=0;i<20&&ShortcutKeysDown();i++)await Task.Delay(30);
        if(ShortcutKeysDown()||!IsSameEditor(editor)||!GuardUnchanged()){PasteLog("선택 복사 중단","단축키 눌림 또는 편집기 상태 변경");return null;}
        Forms.IDataObject? previous;
        try{previous=Forms.Clipboard.GetDataObject();}catch{PasteLog("선택 복사 중단","클립보드 열기 실패");return null;}
        uint before=GetClipboardSequenceNumber(),copied=0;
        string text="";EditorStyle style=EditorStyle.Empty;
        int blankReads=0;uint blankSequence=0;bool confirmedBlank=false;
        try{
            PasteLog("선택 복사 입력",NativeInput.Chord(0x11,0x43));
            for(int i=0;i<30;i++){
                await Task.Delay(35);
                if(!IsSameEditor(editor)||!GuardUnchanged())return null;
                copied=GetClipboardSequenceNumber();
                if(copied!=before){
                    try{
                        if(Forms.Clipboard.ContainsText()){
                            text=Forms.Clipboard.GetText();
                            if(onConfirmedBlank!=null&&ExternalReview.IsHwpBlankClipboard(text)){
                                // Allow delayed clipboard rendering to finish. Require three
                                // consecutive fresh empty reads of the same clipboard generation.
                                if(blankSequence!=copied){blankSequence=copied;blankReads=0;}
                                if(++blankReads<3)continue;
                                confirmedBlank=true;break;
                            }
                            if(readStyle)style=ReadClipboardStyle();break;
                        }
                        blankReads=0;
                    }catch{blankReads=0;}
                }
            }
            if(copied==before||string.IsNullOrWhiteSpace(text)){
                if(confirmedBlank&&GetClipboardSequenceNumber()==copied&&IsSameEditor(editor)&&GuardUnchanged())onConfirmedBlank?.Invoke();
                PasteLog("선택 복사 중단",copied==before?"클립보드 갱신 없음":confirmedBlank?"빈 문단 클립보드 확인":"복사한 텍스트 없음");return null;
            }
        }finally{
            // Best-effort restore only if no unrelated clipboard change occurred.
            if(copied!=0&&copied!=before&&GetClipboardSequenceNumber()==copied&&IsSameEditor(editor)){
                try{if(previous!=null)Forms.Clipboard.SetDataObject(previous,true,3,50);else Forms.Clipboard.Clear();}catch{}
            }
        }
        return BuildCapture(text,full,editor,"선택 영역 복사","선택된 범위만 가져왔습니다. 전체 문서 검증은 먼저 전체 범위를 선택하세요.") with{Style=style};
    }
    void Present(CapturedDocument c,EditorWindow editor,bool show=true){
        sourceWindow=editor.Handle;sourcePid=editor.Pid;lastSourceProcess=c.Process;lastEditorStyle=c.Style??EditorStyle.Empty;
        if(show)ShowWindow();Send("capture",new{c.Text,c.Command,c.X,c.Y,c.Process,c.Method,c.Notice,c.HasMarker,c.CanReturn});
        if(c.Notice!="")Send("notice",c.Notice);
    }
    [StructLayout(LayoutKind.Sequential)] struct LastInput {public uint Size;public uint Tick;}
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput value);
    static uint? InputStamp(){
        var info=new LastInput{Size=(uint)Marshal.SizeOf<LastInput>()};
        return GetLastInputInfo(ref info)?info.Tick:null;
    }
    static string Fingerprint(string value)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    static bool InsertEditor(EditorWindow editor)=>new[]{"Hwp","Hanword","WINWORD","notepad","wordpad"}.Contains(editor.Process,StringComparer.OrdinalIgnoreCase);
    bool GuardUnchanged()=>activeInputGuard?.Unchanged!=false;
    bool Stable(EditorWindow editor,uint stamp)=>IsSameEditor(editor)&&!ShortcutKeysDown()&&
        (activeInputGuard is InputGuard guard?guard.Unchanged:InputStamp()==stamp);
    async Task<uint?> WaitForRelease(EditorWindow editor){
        for(int i=0;i<30&&ShortcutKeysDown();i++)await Task.Delay(30);
        await Task.Delay(120);
        return IsSameEditor(editor)&&!ShortcutKeysDown()?InputStamp():null;
    }
    bool SelectVerifiedParagraphEnd(CapturedDocument c,EditorWindow editor,uint stamp){
        if(c.AnchorDocument==""||!Stable(editor,stamp))return false;
        try{
            var el=AutomationElement.FocusedElement;
            if(el==null||el.Current.ProcessId!=(int)editor.Pid||el.Current.IsPassword||string.Join(",",el.GetRuntimeId())!=c.AnchorRuntime)return false;
            if(!el.TryGetCurrentPattern(TextPattern.Pattern,out var p)||p is not TextPattern t)return false;
            var selections=t.GetSelection();if(selections.Length!=1)return false;
            var r=selections[0].Clone();r.ExpandToEnclosingUnit(TextUnit.Paragraph);
            var raw=r.GetText(30001);if(!ExternalReview.SameSingleParagraph(raw,c.RawText))return false;
            if(Fingerprint(t.DocumentRange.GetText(30001))!=c.AnchorDocument)return false;
            var prefix=t.DocumentRange.Clone();prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End,r,TextPatternRangeEndpoint.Start);
            if(Fingerprint(prefix.GetText(30001))!=c.AnchorPrefix)return false;
            string expected=raw.TrimEnd('\r','\n');
            for(int i=0;i<4&&r.GetText(30001)!=expected;i++)
                if(r.MoveEndpointByUnit(TextPatternRangeEndpoint.End,TextUnit.Character,-1)==0)return false;
            if(r.GetText(30001)!=expected||!Stable(editor,stamp))return false;
            r.MoveEndpointByRange(TextPatternRangeEndpoint.Start,r,TextPatternRangeEndpoint.End);
            r.Select();
            var selected=t.GetSelection();
            return selected.Length==1&&selected[0].CompareEndpoints(TextPatternRangeEndpoint.Start,r,TextPatternRangeEndpoint.Start)==0&&
                selected[0].CompareEndpoints(TextPatternRangeEndpoint.End,r,TextPatternRangeEndpoint.End)==0&&Stable(editor,stamp);
        }catch{return false;}
    }
    async Task<string?> VerifySelectedBlock(CapturedDocument c,EditorWindow editor,uint stamp){
        if(!settings.ExternalSelectionInsert)return "선택 영역 기준 자동 삽입이 꺼져 있습니다. 환경설정 → 단축키·출력에서 확인하세요.";
        if(c.Method is not ("선택 영역 복사" or "수동 복사 텍스트" or "UI Automation (문단/선택)"))return "현재 읽기 방식은 선택 영역 자동 삽입을 지원하지 않습니다.";
        bool hwp=IsHwp(editor);
        var captured=hwp?ExternalReview.HwpSelection(c.RawText):(ExternalReview.SelectionBody(c.RawText),0);
        PasteLog("선택 범위 검사",$"길이={c.RawText.Length}, 끝 줄바꿈={captured.Item2}, 단일 문단={captured.Item1!=null}");
        if(captured.Item1==null)return "한 문단의 본문만 선택해 주세요. 여러 문단, 표 셀 또는 과도한 줄바꿈이 포함되면 자동 삽입할 수 없습니다.";
        if(!Stable(editor,stamp))return "검증 중 포커스 또는 입력이 바뀌었습니다.";
        // Re-copy the unchanged original selection. A missing read can be retried,
        // but an actual mismatch must stop without sending navigation keys.
        for(int attempt=1;attempt<=2;attempt++){
            if(!Stable(editor,stamp)||cancellation?.IsCancellationRequested==true)return "원래 편집기가 바뀌었거나 검증이 취소되었습니다.";
            var check=await CopySelection(editor,false,false);
            bool matched=check!=null&&(hwp?ExternalReview.SameHwpSelection(c.RawText,check.RawText):ExternalReview.SameSingleParagraph(check.RawText,c.RawText));
            PasteLog("선택 문단 비교",$"시도={attempt}, 일치={matched}, 원본 길이={c.RawText.Length}, 복사 길이={check?.RawText.Length??0}");
            if(matched&&IsSameEditor(editor)&&GuardUnchanged())return null;
            if(check!=null)return "재복사한 문단이 처음 검증한 원문과 일치하지 않습니다.";
            if(attempt==1)await Task.Delay(220);
        }
        return "선택 문단 재복사에 실패했습니다. 한글에서 원문을 다시 선택해 실행하세요.";
    }
    static bool IsHwp(EditorWindow editor)=>editor.Process.Equals("Hwp",StringComparison.OrdinalIgnoreCase)||editor.Process.Equals("Hanword",StringComparison.OrdinalIgnoreCase);
    // HWP has an explicit paragraph-end shortcut. Right Arrow may move from
    // the active end of a block rather than simply collapsing it.
    async Task<bool> MoveHwpParagraphEnd(EditorWindow editor){
        if(!IsSameEditor(editor)||ShortcutKeysDown()||!GuardUnchanged()||cancellation?.IsCancellationRequested==true)return false;
        PasteLog("한글 블록 해제 Esc",NativeInput.Chord(0,0x1b));
        await Task.Delay(120);
        if(!IsSameEditor(editor)||ShortcutKeysDown()||!GuardUnchanged()||cancellation?.IsCancellationRequested==true)return false;
        PasteLog("한글 문단 끝 Alt+End",NativeInput.Chord(0x12,0x23));
        await Task.Delay(140);
        return IsSameEditor(editor)&&!ShortcutKeysDown()&&GuardUnchanged()&&cancellation?.IsCancellationRequested!=true;
    }
    // HWP-specific full-paragraph probe. The source block was already copied and
    // compared by VerifySelectedBlock. Do not infer the insertion point from the
    // number of arrow-key presses or accept a suffix-only match.
    async Task<bool> VerifyHwpFullParagraphEnd(CapturedDocument c,EditorWindow editor){
        bool Ready()=>activeInputGuard?.Unchanged==true&&IsSameEditor(editor)&&!ShortcutKeysDown()&&cancellation?.IsCancellationRequested!=true;
        if(!Ready())return false;
        bool probeActive=false;
        try{
            PasteLog("한글 전체 문단 검사 시작");
            bool matched=false,movePrevious=false;
            int movedBack=0,sameRetry=0;
            // Up to two preceding paragraph steps, only within the original
            // trailing marks, after the original block has been re-copied exactly.
            // A non-empty mismatch, clipboard failure or guard change cannot
            // authorize traversal to another paragraph.
            int maxAttempts=2+ExternalReview.HwpSelection(c.RawText).TrailingBreaks;
            for(int attempt=1;attempt<=maxAttempts;attempt++){
                if(!Ready())return false;
                PasteLog("한글 블록 해제 Esc",NativeInput.Chord(0,0x1b));
                probeActive=false;
                await Task.Delay(attempt==1?140:220);
                if(!Ready())return false;
                if(movePrevious){
                    PasteLog("한글 빈 문단에서 이전 문단 Ctrl+Up",NativeInput.Chord(0x11,0x26));
                    movedBack++;
                    movePrevious=false;
                    await Task.Delay(250);
                    if(!Ready())return false;
                }
                PasteLog("한글 문단 처음 Alt+Home",NativeInput.Chord(0x12,0x24));
                await Task.Delay(attempt==1?140:220);
                if(!Ready())return false;
                PasteLog("한글 블록 설정 F3",NativeInput.Chord(0,0x72));
                probeActive=true;
                await Task.Delay(attempt==1?120:220);
                if(!Ready())return false;
                PasteLog("한글 문단 끝 Alt+End",NativeInput.Chord(0x12,0x23));
                await Task.Delay(attempt==1?180:280);
                if(!Ready())return false;
                bool confirmedBlank=false;
                var check=await CopySelection(editor,false,false,()=>confirmedBlank=true);
                matched=check!=null&&ExternalReview.HwpFullParagraphMatches(c.RawText,check.RawText);
                PasteLog("한글 전체 문단 비교",$"시도={attempt}, 일치={matched}, 원본 길이={c.RawText.Length}, 복사 길이={check?.RawText.Length??0}, 빈 문단 확인={confirmedBlank}, 이전 이동={movedBack}");
                if(matched)break;
                if(check!=null||!Ready())return false;
                if(ExternalReview.CanStepBackHwp(c.RawText,confirmedBlank,movedBack)){
                    movePrevious=true;
                    PasteLog("한글 빈 문단 복구",$"확인된 끝 줄바꿈 범위 내 이동 예정={movedBack+1}");
                }else if(!confirmedBlank&&sameRetry++==0){
                    PasteLog("한글 선택 재구성","복사 확인 실패 · 동일 위치 한 번 재시도");
                }else return false;
            }
            if(!matched||!Ready())return false;
            // Selection is the exact source paragraph, built from paragraph start
            // to paragraph end, excluding the delimiter. Esc removes the selection;
            // Alt+End moves within the verified paragraph, not to the next one.
            bool moved=await MoveHwpParagraphEnd(editor);
            if(moved)probeActive=false;
            PasteLog("한글 전체 문단 확인 완료",$"끝 이동={moved}");
            return moved&&Ready();
        }finally{
            // Clear only our own temporary selection and only while the original
            // editor remains undisturbed. Never send keys into a changed window.
            if(probeActive&&Ready())PasteLog("임시 블록 해제 Esc",NativeInput.Chord(0,0x1b));
        }
    }
    record InsertOutcome(bool Sent,string Reason);
    async Task<InsertOutcome> InsertDraft(CapturedDocument c,EditorWindow editor,uint? stamp,Finding finding){
        PasteLog("삽입 정책 검사","상태="+finding.Status);
        if(finding.Status is "원문 확인 · AI 검토 실패" or "AI 검토 실패"){
            // Diagnostic categories only, never raw exception text, document or API credentials.
            string reason=finding.Warnings.FirstOrDefault(w=>w.StartsWith("AI 검토:",StringComparison.Ordinal))??"";
            string category=reason.Contains("입력")&&(reason.Contains("한도")||reason.Contains("길"))?"입력 한도":
                reason.Contains("시간")?"시간 초과":reason.Contains("연결")?"연결":
                reason.Contains("형식")||reason.Contains("완결")?"응답 형식/완결":
                reason.Contains("모델")?"모델": "기타 AI 오류";
            PasteLog("AI 검토 실패 분류",category);
        }
        if(!ReviewBox.CanInsert(settings,c.Command,finding))return new(false,$"자동 삽입 대상이 아닙니다. 검토 상태: {finding.Status}.");
        if(!InsertEditor(editor))return new(false,editor.Process.Equals("EXCEL",StringComparison.OrdinalIgnoreCase)?"Excel은 기존 셀 보호를 위해 자동 삽입하지 않습니다. 최근 검토사항 박스 복사 또는 Excel용 검토사항 복사 후 빈 영역에 붙여넣으세요.":"자동 삽입 지원 편집기가 아닙니다.");
        if(stamp==null||!Stable(editor,stamp.Value)){
            PasteLog("입력 안정성 검사",$"초기 시각 있음={stamp.HasValue}, 현재 원래 창={IsSameEditor(editor)}, 단축키 눌림={ShortcutKeysDown()}, 입력 시각 일치={stamp.HasValue&&InputStamp()==stamp}, 입력 감시={activeInputGuard?.Active}, 변경={activeInputGuard?.Changes}");
            if(activeInputGuard!=null&&!GuardUnchanged())return new(false,"검증 중 키 입력·클릭·스크롤·창 전환이 감지되어 원문 보호를 위해 자동 삽입하지 않았습니다.");
            if(activeInputGuard==null&&c.AnchorDocument!=""&&IsSameEditor(editor)&&!ShortcutKeysDown()){
                stamp=InputStamp();
                PasteLog("입력 변화 감지","UIA 원문·문단 위치 재확인");
            }else return new(false,"검증 중 편집기 위치 또는 사용자 입력이 바뀌었습니다.");
        }
        if(stamp==null||!Stable(editor,stamp.Value))return new(false,"원래 문서 포커스가 바뀌었습니다.");
        if(await SafePasswordCheck(editor)||!Stable(editor,stamp.Value))return new(false,"편집기 포커스·보안 상태를 확인하지 못했습니다.");
        Forms.IDataObject? old;
        try{old=Forms.Clipboard.GetDataObject();}catch{return new(false,"클립보드를 열지 못했습니다.");}
        uint pasted=0;bool sent=false;
        try{
            PasteLog("문단 위치 검사",c.AnchorDocument!=""?"UIA 위치 정보 있음":"선택 영역 방식");
            bool anchored=c.AnchorDocument!=""&&await Task.Run(()=>SelectVerifiedParagraphEnd(c,editor,stamp.Value));
            if(anchored){
                if(!Stable(editor,stamp.Value))return new(false,"원래 문서의 포커스가 바뀌었습니다.");
            }else{
                PasteLog("선택 문단 재확인");
                var selectionError=await VerifySelectedBlock(c,editor,stamp.Value);
                if(selectionError!=null)return new(false,selectionError);
                var before=InputStamp();if(before==null||!Stable(editor,before.Value))return new(false,"선택 문단 확인 후 포커스가 바뀌었습니다.");
                if(IsHwp(editor)){
                    if(activeInputGuard?.Unchanged!=true)return new(false,"한글 문단 위치를 안전하게 확인할 입력 감시를 사용할 수 없습니다.");
                    if(!await VerifyHwpFullParagraphEnd(c,editor))
                        return new(false,"한글 재선택 또는 문단 끝 위치를 확인하지 못했습니다. 원문 보호를 위해 삽입을 중단했습니다. 문단 전체를 다시 선택하고 실행하세요.");
                }else{
                    // Keep the original suffix probe for other editors.
                    PasteLog("선택 해제 입력",NativeInput.Chord(0,0x27));
                    await Task.Delay(80);
                    if(!IsSameEditor(editor)||ShortcutKeysDown()||!GuardUnchanged())return new(false,"선택 끝 위치를 확인하지 못했습니다.");
                    var body=ExternalReview.SelectionBody(c.RawText);if(body==null)return new(false,"한 문단으로 확인할 수 없습니다.");
                    var (count,expected)=ExternalReview.EndProbe(body);
                    PasteLog("끝부분 선택 입력",NativeInput.Chord(0x10,0x25,count));
                    await Task.Delay(80);
                    if(!IsSameEditor(editor)||ShortcutKeysDown()||!GuardUnchanged()||cancellation?.IsCancellationRequested==true)return new(false,"원래 편집기가 바뀌었거나 검증이 취소되었습니다.");
                    var suffix=await CopySelection(editor,false,false);
                    string? actual=suffix==null?null:ExternalReview.SelectionBody(suffix.RawText);
                    bool matches=actual==expected;
                    PasteLog("끝부분 비교",$"일치={matches}, 예상 길이={expected.Length}, 복사 길이={suffix?.RawText.Length??0}, 비교 가능={actual!=null}");
                    if(!matches||!IsSameEditor(editor)||!GuardUnchanged())
                        return new(false,"선택 문단 끝부분이 일치하지 않습니다.");
                    PasteLog("선택 해제 입력",NativeInput.Chord(0,0x27));
                    await Task.Delay(80);
                }
            }
            var finalStamp=InputStamp();
            if(cancellation?.IsCancellationRequested==true||finalStamp==null||!Stable(editor,finalStamp.Value)||await SafePasswordCheck(editor)||!Stable(editor,finalStamp.Value))return new(false,"붙여넣기 직전 문서 위치 또는 보안 상태가 바뀌었습니다.");
            var expectedBox=PutReviewBox(finding,true);pasted=GetClipboardSequenceNumber();
            string outputFormat=EditorStyle.OutputFormat(editor.Process,settings.ExternalBoxFormat);
            bool clipboardVerified=false;
            for(int attempt=0;attempt<4;attempt++){
                if(!Stable(editor,finalStamp.Value)||GetClipboardSequenceNumber()!=pasted||cancellation?.IsCancellationRequested==true)
                    return new(false,"붙여넣기 직전 포커스 또는 클립보드가 바뀌었습니다.");
                try{
                    var data=Forms.Clipboard.GetDataObject();
                    var framed=data?.GetData(Forms.DataFormats.UnicodeText,false) as string;
                    var rich=outputFormat=="text"?null:data?.GetData(Forms.DataFormats.Rtf,false) as string;
                    clipboardVerified=ReviewBox.MatchesClipboard(expectedBox,framed,rich,outputFormat!="text");
                }catch(System.Runtime.InteropServices.ExternalException){}
                if(clipboardVerified)break;
                if(attempt<3)await Task.Delay(70);
            }
            if(!clipboardVerified)return new(false,"클립보드에서 검토사항 박스 전체 내용과 지정 서식을 확인하지 못했습니다.");
            PasteLog("클립보드 박스 확인",outputFormat);
            var usedStyle=(settings.ExternalStyleAuto?lastEditorStyle:EditorStyle.Empty).ForWidth(settings.ExternalWidthMode,settings.ExternalWidthMm);
            PasteLog("박스 서식",$"자동 맞춤={settings.ExternalStyleAuto}, 글자 크기={usedStyle.BodyPoints:0.##}pt, 폭 모드={settings.ExternalWidthMode}, 표 폭={(usedStyle.Width*25.4/1440):0.0}mm, 폭 지정={usedStyle.HasWidth}, 표 나눔 방지={settings.ExternalKeepTogether}, 배경 정보={usedStyle.Background.HasValue}");
            if(!Stable(editor,finalStamp.Value)||GetClipboardSequenceNumber()!=pasted)return new(false,"붙여넣기 직전 포커스 또는 클립보드가 바뀌었습니다.");
            PasteLog("붙여넣기 입력 전송",NativeInput.Chord(0x11,0x56));sent=true;
            await Task.Delay(400);
            return new(true,ReviewBox.IsIncompleteNote(finding)?"검증 미완료 사항과 별도 표현 정리 문안(있는 경우)을 박스로 붙여넣도록 요청했습니다.":"검토사항 박스 붙여넣기 요청을 보냈습니다. 문서에서 위치와 서식을 확인하세요.");
        }finally{
            if(!sent&&pasted!=0&&GetClipboardSequenceNumber()==pasted){
                try{if(old!=null)Forms.Clipboard.SetDataObject(old,true,3,50);else Forms.Clipboard.Clear();}catch{}
            }
            if(sent)tray.ShowBalloonTip(4500,"LawCheck AI","검토사항 박스 붙여넣기 요청을 보냈습니다. 필요 시 Ctrl+Z로 되돌리세요.",Forms.ToolTipIcon.Info);
        }
    }
    async Task ReviewExternal(CapturedDocument c,EditorWindow editor){
        var stamp=await WaitForRelease(editor);
        uint initialClipboard=GetClipboardSequenceNumber();
        bool insertMode=settings.ExternalOutput=="insert";
        if(insertMode){
            lastInsertStatus="백그라운드 검증 중입니다.";PasteLog("자동 삽입 시작",c.Process+" · "+c.Method);ShowPasteStatus();
            if(activeInputGuard!=null&&(!IsSameEditor(editor)||ShortcutKeysDown()))activeInputGuard.Mark(InputGuard.Change.Startup);
            PasteLog("입력 감시 상태",activeInputGuard==null?"기존 엄격 검사":"마우스 이동 허용 · 키 입력/클릭/스크롤/창 전환 검사");
        }
        lastFinding=null;
        Present(c,editor,false);
        busy=true;cancellation=new();Send("busy",true);
        if(!insertMode)tray.ShowBalloonTip(1800,"LawCheck AI","백그라운드 검증 중입니다.",Forms.ToolTipIcon.Info);
        try{
            var finding=await new Reviewer(settings,oc,key).Run(c.Command,c.Text,true,cancellation.Token,stage=>Send("progress",stage));
            SendFinding(finding);
            if(exit||IsDisposed)return;
            if(!insertMode){ShowWindow();return;}
            if(cancellation.IsCancellationRequested)return;
            InsertOutcome outcome;
            try{outcome=await InsertDraft(c,editor,stamp,finding);}
            catch(InvalidOperationException ex){outcome=new(false,ex.Message);}
            catch(Exception ex){PasteLog("오류 형식",ex.GetType().Name);outcome=new(false,"검토사항 박스 붙여넣기 중 오류가 발생했습니다.");}
            if(outcome.Sent){lastInsertStatus=outcome.Reason+" (Windows 입력 전송 성공, 실제 문서 반영은 편집기에서 확인)";PasteLog("입력 전송 완료");ShowPasteStatus();Send("notice",lastInsertStatus);return;}
            // No foreground takeover in insert mode, including errors and whole-document/guideline results.
            // Preserve an unrelated clipboard change; the explicit tray action is always available.
            bool copied=false;
            if(ReviewBox.CanCopy(finding)&&GetClipboardSequenceNumber()==initialClipboard){
                try{PutReviewBox(finding,false);copied=true;}catch{}
            }
            if(activeInputGuard!=null)PasteLog("입력 감시 결과",$"활성={activeInputGuard.Active}, 변화={activeInputGuard.Changes}");
            string notice=outcome.Reason+(copied?" 검토사항 박스를 복사했습니다. 원문 아래에 커서를 놓고 Ctrl+V를 누르세요.":" 트레이에서 최근 검토사항 박스 복사 또는 열기를 선택하세요.");
            lastInsertStatus=notice;PasteLog("자동 삽입 중단",outcome.Reason);ShowPasteStatus();Send("notice",notice);tray.ShowBalloonTip(5500,"LawCheck AI",notice,Forms.ToolTipIcon.Warning);
        }catch(OperationCanceledException){if(insertMode)lastInsertStatus="검증 취소";Send("cancelled","검증을 취소했습니다.");tray.ShowBalloonTip(2000,"LawCheck AI","검증 취소",Forms.ToolTipIcon.Info);}
        catch(Exception ex){
            if(!insertMode)ShowWindow();
            Send("error",ex.Message);
            if(insertMode){lastInsertStatus="검증 실행 실패. 트레이의 열기에서 오류 내용을 확인하세요.";tray.ShowBalloonTip(4500,"LawCheck AI",lastInsertStatus,Forms.ToolTipIcon.Warning);}
        }
        finally{activeInputGuard?.Dispose();activeInputGuard=null;busy=false;cancellation.Dispose();cancellation=null;Send("busy",false);}
    }
    async Task CaptureHotkey(bool full,bool clipboard){
        if(!ready||busy||captureBusy||updating){if(ready)tray.ShowBalloonTip(2000,"LawCheck AI","현재 작업이 끝난 후 다시 호출하세요.",Forms.ToolTipIcon.Info);return;}
        var editor=ForegroundEditor();
        if(editor==null){
            if(GetForegroundWindow()!=Handle)tray.ShowBalloonTip(2000,"LawCheck AI","허용된 편집기에서 단축키를 눌러 주세요.",Forms.ToolTipIcon.Info);
            return;
        }
        captureBusy=true;popup?.Hide();
        try{
            // Arm the short-lived guard BEFORE reading the source selection.
            // This removes the gap where a moving pointer during guard setup
            // used to invalidate a previously captured input timestamp.
            if(settings.ExternalOutput=="insert"&&ExternalReview.CanBackground(settings)&&InsertEditor(editor)){
                var release=await WaitForRelease(editor);
                if(release==null)return;
                activeInputGuard=InputGuard.TryStart(editor.Handle,NativeInput.InjectionTag);
                PasteLog("입력 감시 시작",activeInputGuard==null?"등록 실패 · 기존 엄격 검사":"등록 성공 · 마우스 이동 허용");
                if(!IsSameEditor(editor)||ShortcutKeysDown()||!GuardUnchanged())return;
            }
            CapturedDocument? c=null;
            if(clipboard){
                // This shortcut is explicit; the user must have manually copied the intended text.
                if(!IsSameEditor(editor)||await SafePasswordCheck(editor)||!IsSameEditor(editor))return;
                var text=Forms.Clipboard.ContainsText()?Forms.Clipboard.GetText():"";
                if(!string.IsNullOrWhiteSpace(text))c=BuildCapture(text,full,editor,"수동 복사 텍스트","클립보드 내용입니다. 현재 문서와 일치하는지 확인하세요.") with{Style=ReadClipboardStyle()};
            }else{
                try{c=await Task.Run(()=>ReadFocused(editor,full,false)).WaitAsync(TimeSpan.FromSeconds(2));}catch(CaptureRejectedException){throw;}catch{}
                if(c==null&&IsSameEditor(editor))c=await CopySelection(editor,full);
            }
            if(c!=null&&GuardUnchanged()){if(ExternalReview.CanBackground(settings))await ReviewExternal(c,editor);else Present(c,editor);return;}
            if(IsSameEditor(editor))tray.ShowBalloonTip(4500,"LawCheck AI",$"문단을 블록 선택한 후 {HotkeyName(0)}, 또는 직접 복사 후 {HotkeyName(2)}를 누르세요.",Forms.ToolTipIcon.Info);
        }catch(InvalidOperationException ex){
            tray.ShowBalloonTip(3500,"LawCheck AI",ex.Message,Forms.ToolTipIcon.Warning);
        }catch{tray.ShowBalloonTip(3500,"LawCheck AI",$"문서를 읽지 못했습니다. 선택 후 Ctrl+C, {HotkeyName(2)}를 이용하세요.",Forms.ToolTipIcon.Info);}
        finally{activeInputGuard?.Dispose();activeInputGuard=null;captureBusy=false;}
    }
    sealed class SuggestionWindow:Forms.Form {protected override bool ShowWithoutActivation=>true;}
    async Task Watch(){
        if(!settings.ExternalSuggestions||captureBusy||busy||updating)return;
        if(popup?.Visible==true){
            var foreground=GetForegroundWindow();
            if(foreground==popupOrigin||foreground==popup.Handle)return;
            popup.Hide();lastSeen="";
        }
        var editor=ForegroundEditor();if(editor==null){lastSeen="";return;}
        captureBusy=true;
        try{
            var c=await Task.Run(()=>ReadFocused(editor,false,true)).WaitAsync(TimeSpan.FromSeconds(2));
            if(c==null||!c.HasMarker||!IsSameEditor(editor)){lastSeen="";return;}
            // Only show autocomplete for a standalone prefix. Complete commands are executed with the explicit hotkey.
            if(c.Text.Trim()!=""||(!Commands.PrimaryCommands.Contains(c.Command)&&c.Command!="쳇_"&&c.Command!="쳇전문_"))return;
            var signature=editor.Handle.ToString()+":"+c.Command;
            if(lastSeen==signature)return;lastSeen=signature;
            popupOrigin=editor.Handle;popup?.Dispose();popup=new SuggestionWindow{Text="LawCheck AI 명령어",Width=320,Height=112,StartPosition=Forms.FormStartPosition.Manual,FormBorderStyle=Forms.FormBorderStyle.FixedToolWindow,ShowInTaskbar=false,TopMost=true};
            var area=Forms.Screen.FromPoint(new(c.X,c.Y)).WorkingArea;
            popup.Location=new(Math.Clamp(c.X,area.Left,Math.Max(area.Left,area.Right-popup.Width)),Math.Clamp(c.Y+20,area.Top,Math.Max(area.Top,area.Bottom-popup.Height)));
            var list=new Forms.ListBox{Dock=Forms.DockStyle.Fill};list.Items.AddRange(Commands.PrimaryCommands.Cast<object>().ToArray());popup.Controls.Add(list);
            void Pick(){
                if(list.SelectedItem is not string n)return;popup.Hide();
                Present(c with{Command=(c.Command=="쳇전문_"?"쳇전문_":"")+n},editor);
            }
            list.DoubleClick+=(_,_)=>Pick();list.KeyDown+=(_,e)=>{if(e.KeyCode==Forms.Keys.Enter)Pick();if(e.KeyCode==Forms.Keys.Escape)popup.Hide();};
            popup.Show();
        }catch(TimeoutException){lastSeen="";}catch{}finally{captureBusy=false;}
    }
}
