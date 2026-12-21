using System;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;
namespace LawCheckAI;
public sealed class UpdateDialog:Forms.Form {
    readonly UpdateClient client=new();
    readonly Version current;
    readonly Forms.Label versions=new(){AutoSize=true,Text="버전 확인 중…"};
    readonly Forms.Label status=new(){AutoSize=true,Text="GitHub에서 공개 배포 정보를 확인합니다."};
    readonly Forms.TextBox notes=new(){Multiline=true,ReadOnly=true,ScrollBars=Forms.ScrollBars.Vertical,Dock=Forms.DockStyle.Fill,WordWrap=true};
    readonly Forms.ProgressBar progress=new(){Dock=Forms.DockStyle.Fill,Visible=false};
    readonly Forms.Button install=new(){Text="업데이트 설치",AutoSize=true,Enabled=false};
    readonly Forms.Button close=new(){Text="닫기",AutoSize=true};
    readonly Forms.Button retry=new(){Text="다시 확인",AutoSize=true,Visible=false};
    readonly Forms.Button manual=new(){Text="배포 페이지 열기",AutoSize=true,Visible=false};
    readonly CancellationTokenSource cts=new();
    UpdateRelease? release;bool running,closingRequested;
    public VerifiedUpdate? Result{get;private set;}
    public UpdateDialog(Version version){
        current=new Version(version.Major,version.Minor,Math.Max(0,version.Build));
        Text="LawCheck AI · 새 버전 확인";ClientSize=new Size(560,405);MinimumSize=new Size(520,370);
        StartPosition=Forms.FormStartPosition.CenterParent;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        Font=new Font("맑은 고딕",10);
        var layout=new Forms.TableLayoutPanel{Dock=Forms.DockStyle.Fill,Padding=new Forms.Padding(20),ColumnCount=1,RowCount=5};
        layout.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));layout.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        layout.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent,100));layout.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Absolute,22));layout.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        versions.Font=new Font(Font,FontStyle.Bold);versions.Margin=new Forms.Padding(3,0,3,8);
        status.Margin=new Forms.Padding(3,0,3,12);
        var buttons=new Forms.FlowLayoutPanel{Dock=Forms.DockStyle.Fill,AutoSize=true,FlowDirection=Forms.FlowDirection.RightToLeft,Padding=new Forms.Padding(0,10,0,0)};
        buttons.Controls.Add(close);buttons.Controls.Add(install);buttons.Controls.Add(retry);buttons.Controls.Add(manual);
        layout.Controls.Add(versions,0,0);layout.Controls.Add(status,0,1);layout.Controls.Add(notes,0,2);layout.Controls.Add(progress,0,3);layout.Controls.Add(buttons,0,4);Controls.Add(layout);
        close.Click+=(_,_)=>Close();install.Click+=async(_,_)=>await Download();
        retry.Click+=async(_,_)=>await Check();
        manual.Click+=(_,_)=>{try{Process.Start(new ProcessStartInfo("https://github.com/younsoop/LawCheckAI/releases"){UseShellExecute=true});}catch{Forms.MessageBox.Show(this,"브라우저를 열지 못했습니다.");}};
        Shown+=async(_,_)=>await Check();
        FormClosing+=(_,e)=>{if(running){e.Cancel=true;closingRequested=true;cts.Cancel();status.Text="작업 취소 중…";}};
        FormClosed+=(_,_)=>cts.Dispose();
    }
    async Task Check(){
        if(running)return;running=true;install.Enabled=false;retry.Visible=false;manual.Visible=false;notes.Clear();status.Text="버전 정보 확인 중…";versions.Text=$"현재 버전  {current}     ·     최신 버전 확인 중";
        try{
            release=await client.Check(cts.Token);
            versions.Text=$"현재 버전  {current}     ·     배포 버전  {release.Version}";
            status.Text=release.Version<=current?"확인된 배포 버전이 현재 버전 이하입니다.":
                release.Ready?$"새 버전 발견 · {(release.Preview?"시험 배포":"정식 배포")} · {release.SetupBytes/1048576.0:F1} MB":"새 버전이 있지만 설치파일이 아직 준비되지 않았습니다.";
            retry.Visible=true;manual.Visible=true;
            notes.Text=release.Verification+"\r\n\r\n"+(release.Preview?"[시험 배포]\r\n":"[정식 배포]\r\n")+(string.IsNullOrWhiteSpace(release.Notes)?"등록된 변경 내역이 없습니다.":release.Notes.Replace("\n","\r\n"));
            install.Enabled=release.Ready&&release.Version>current;
        }catch(OperationCanceledException){status.Text=cts.IsCancellationRequested?"취소했습니다.":"버전 확인 시간이 초과되었습니다.";}
        catch(Exception ex){
            status.Text="버전 확인 실패";versions.Text=$"현재 버전  {current}     ·     최신 버전 확인 불가";
            notes.Text=ex is InvalidOperationException?ex.Message.Replace("\n","\r\n"):"인터넷 연결 또는 GitHub 접근 정책을 확인하세요.";
            retry.Visible=true;manual.Visible=true;
        }
        finally{running=false;if(closingRequested)Close();}
    }
    async Task Download(){
        if(release==null||running||release.Version<=current)return;
        if(Forms.MessageBox.Show(this,"새 버전 설치파일을 내려받아 SHA-256과 크기를 검사합니다. 배포파일은 코드서명되지 않았으므로 출처와 Windows 보안 안내를 확인하세요.\n\n설치 시 LawCheck AI가 종료되고 설치 완료 후 새 버전이 자동 실행됩니다. 화면에 입력한 미저장 문안은 보존되지 않습니다. 저장된 환경설정/OC/색인은 유지됩니다. 무설치판을 사용 중이라면 통합 설치 방식으로 전환됩니다. 계속할까요?","업데이트 확인",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question)!=Forms.DialogResult.Yes)return;
        running=true;install.Enabled=false;close.Text="취소";progress.Visible=true;progress.Value=0;
        status.Text="설치파일 다운로드 및 무결성 확인 중…";
        try{
            var downloaded=await client.Download(release,new Progress<int>(v=>{if(!IsDisposed)progress.Value=Math.Clamp(v,0,100);}),cts.Token);
            if(closingRequested){UpdateClient.Discard(downloaded);return;}
            if(Forms.MessageBox.Show(this,"설치파일 검증을 완료했습니다. LawCheck AI를 종료하고 설치 프로그램을 실행한 후 새 버전을 자동 실행할까요?","설치 시작",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Information)==Forms.DialogResult.Yes){
                Result=downloaded;running=false;DialogResult=Forms.DialogResult.OK;Close();return;
            }
            UpdateClient.Discard(downloaded);status.Text="설치를 취소했습니다. 현재 버전을 유지합니다.";
        }catch(OperationCanceledException){status.Text=cts.IsCancellationRequested?"다운로드 취소":"다운로드 시간이 초과되었습니다.";}
        catch(Exception ex){status.Text="업데이트 다운로드 실패";manual.Visible=true;notes.Text=(ex is InvalidOperationException?ex.Message:"인터넷 연결, 저장 공간 또는 보안 정책을 확인하세요.")+"\r\n\r\n기존 버전은 변경되지 않았습니다.";}
        finally{running=false;if(!IsDisposed){close.Text="닫기";progress.Visible=false;install.Enabled=!closingRequested&&release.Ready&&release.Version>current;}if(closingRequested&&!IsDisposed)Close();}
    }
}
