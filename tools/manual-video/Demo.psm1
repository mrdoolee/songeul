# 손글 사용법 영상 녹화·조작 모듈.
# 가상 자료로 따로 떼어 낸 데이터 폴더에서 손글을 띄우고, UI Automation으로 조작하며, ffmpeg로 손글 창 자리만 녹화한다.
# 조작마다 녹화 시작 후 초·자막·창 기준 좌표를 events.jsonl에 남기고, Render.ps1이 그것으로 자막·클릭 표시를 입힌다.
# 좌표는 모두 물리 픽셀이다(이 모듈은 불러올 때 프로세스를 모니터별 DPI 인식으로 바꾼다).

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
if (-not ('Demo.Native' -as [type])) {
    Add-Type -Language CSharp @'
using System;
using System.Runtime.InteropServices;
namespace Demo {
public static class Native {
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public UNION u; }

    public static void TypeChar(char c) {
        var down = new INPUT { type = 1 }; down.u.ki = new KEYBDINPUT { wScan = c, dwFlags = 4 };
        var up = new INPUT { type = 1 }; up.u.ki = new KEYBDINPUT { wScan = c, dwFlags = 4 | 2 };
        SendInput(2, new[] { down, up }, Marshal.SizeOf(typeof(INPUT)));
    }
    /// <summary>DWM이 그리는 실제 창 테두리(그림자 제외).</summary>
    public static RECT FrameRect(IntPtr h) { RECT r; DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))); return r; }
}
}
'@
}
# -4: DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2. UIA 좌표·커서 좌표·ffmpeg 좌표를 모두 물리 픽셀로 맞춘다.
[void][Demo.Native]::SetProcessDpiAwarenessContext([IntPtr]::new(-4))

# winget으로 막 설치한 ffmpeg가 이 셸의 PATH에 아직 없을 수 있다.
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
}

$script:RepoRoot =(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:OutRoot = Join-Path $script:RepoRoot 'artifacts\manual'
$script:SingleInstanceMutex = 'Local\OcrMasterpiece.v2'
# 영상 크기(=손글 창의 논리 크기, MainWindow.xaml 기본값). 손글은 시스템 DPI 방식이라 주 모니터에서 그 배율 그대로 그린다.
# 창의 물리 크기는 1440×900에 배율을 곱한 값이고, 녹화할 때 1440×900으로 줄인다.
# 높이는 기본 900 대신 816이다: 주 모니터 오른쪽 아래의 'Windows 정품 인증' 표시(물리 y≈1030부터)가 녹화 범위에 들어오지 않게 한다.
$script:Width = 1440
$script:Height = 816
$script:Scale = 1.0
$script:App = $null
$script:Hwnd = [IntPtr]::Zero
$script:DataDir = $null
$script:Recorder = $null
$script:RecOrigin = $null
$script:ClipName = $null
$script:EventsPath = $null
$script:Clock = $null

function Get-DemoOutRoot { $script:OutRoot }

# 데모는 이 폴더 아래만 쓴다(데이터·스냅숏 복원·앱 실행). 실제 자료(%LOCALAPPDATA%\Songeul, 문서\Songeul)는 그 밖이다.
$script:DemoRoot = 'C:\손글데모'
$script:PidFile = 'C:\손글데모\app.pid'

function Assert-DemoPath {
    <#
    경로가 데모 루트 아래(루트 자체는 아님)인지, 실제 자료 폴더가 아닌지, 가는 길에 정션·심볼릭 링크가 없는지 본다.
    폴더를 만들거나 복사하거나 앱을 띄우기 전에 부른다.
    #>
    param([Parameter(Mandatory)][string]$Path)
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $root = [IO.Path]::GetFullPath($script:DemoRoot).TrimEnd('\')
    $docs = [Environment]::GetFolderPath('MyDocuments')
    foreach ($real in @((Join-Path $env:LOCALAPPDATA 'Songeul'), (Join-Path $env:LOCALAPPDATA 'OcrMasterpiece'),
            (Join-Path $docs 'Songeul'), (Join-Path $docs 'OcrMasterpiece'))) {
        if ($full -ieq $real -or $full.StartsWith($real + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw "실제 자료 폴더는 데모에 쓸 수 없습니다: $full"
        }
    }
    if (-not $full.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "데모 루트($root) 아래 폴더만 쓸 수 있습니다: $full"
    }
    $q = $root
    $steps = @($root)
    foreach ($part in $full.Substring($root.Length).Trim('\').Split('\')) { $q = Join-Path $q $part; $steps += $q }
    foreach ($q in $steps) {
        if (-not (Test-Path -LiteralPath $q)) { break }
        $item = Get-Item -LiteralPath $q -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "데모 경로에 링크(정션·심볼릭 링크)가 있어 쓸 수 없습니다: $q"
        }
    }
}

function Assert-RealAppClosed {
    $m = $null
    if ([System.Threading.Mutex]::TryOpenExisting($script:SingleInstanceMutex, [ref]$m)) {
        $m.Dispose()
        throw '평소 쓰는 손글이 실행 중입니다. 손글을 끈 뒤 다시 실행하세요(앱은 한 번에 하나만 뜹니다).'
    }
}

function Test-DemoReady {
    <# 녹화 전에 어긋난 것이 있으면 이유를 담아 throw한다. #>
    if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw 'ffmpeg가 없습니다. winget install --id Gyan.FFmpeg -e' }
    if (-not $script:DataDir) { throw '데모 데이터 폴더가 정해지지 않았습니다. Start-DemoApp을 먼저 부르세요.' }
    Assert-DemoPath $script:DataDir
    $primary = [System.Windows.Forms.Screen]::PrimaryScreen
    $r = [Demo.Native]::FrameRect($script:Hwnd)
    if ($r.Left -lt $primary.Bounds.Left -or $r.Right -gt $primary.Bounds.Right -or $r.Bottom -gt $primary.WorkingArea.Bottom) {
        throw '손글 창이 주 모니터 작업 영역 안에 있지 않습니다(다른 배율 모니터에서는 흐리게 그려짐).'
    }
    $pw, $ph = Get-PhysicalSize
    if (($r.Right - $r.Left) -ne $pw -or ($r.Bottom - $r.Top) -ne $ph) {
        throw "손글 창 크기가 ${pw}×${ph}(논리 $($script:Width)×$($script:Height))이 아닙니다($($r.Right - $r.Left)×$($r.Bottom - $r.Top))."
    }
}

function Get-PhysicalSize {
    @([int][Math]::Round($script:Width * $script:Scale), [int][Math]::Round($script:Height * $script:Scale))
}

function Start-DemoApp {
    param([Parameter(Mandatory)][string]$DataDir, [Parameter(Mandatory)][string]$ExePath)
    if ([string]::IsNullOrWhiteSpace($DataDir)) { throw 'DataDir가 비었습니다. 실제 데이터를 건드리지 않게 데모 폴더를 꼭 주세요.' }
    Assert-DemoPath $DataDir
    Assert-RealAppClosed
    $script:DataDir = $DataDir
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    $psi = [System.Diagnostics.ProcessStartInfo]::new($ExePath)
    $psi.UseShellExecute = $false
    $psi.WorkingDirectory = Split-Path $ExePath
    $psi.EnvironmentVariables['SONGEUL_DATA_DIR'] = $DataDir
    $psi.EnvironmentVariables.Remove('OCRM_DATA_DIR')
    $script:App = [System.Diagnostics.Process]::Start($psi)
    # Connect-DemoApp이 데모가 띄운 손글에만 붙도록 PID를 남긴다.
    Set-Content -LiteralPath $script:PidFile -Value $script:App.Id -Encoding ASCII
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        $script:App.Refresh()
        if ($script:App.MainWindowHandle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 200
    }
    if ($script:App.MainWindowHandle -eq [IntPtr]::Zero) { throw '손글 창이 30초 안에 뜨지 않았습니다.' }
    $script:Hwnd = $script:App.MainWindowHandle
    [void][Demo.Native]::ShowWindow($script:Hwnd, 9)
    $script:Scale = [Demo.Native]::GetDpiForWindow($script:Hwnd) / 96.0
    Set-DemoWindowBounds
    Start-Sleep -Milliseconds 800
    Test-DemoReady
    Set-DemoFocus
    $script:Hwnd
}

function Set-DemoWindowBounds {
    # SetWindowPos는 보이지 않는 테두리까지 포함하므로, DWM 테두리가 정확히 물리 크기가 되게 보정한다.
    $pw, $ph = Get-PhysicalSize
    $area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $x = $area.Left + [int](($area.Width - $pw) / 2)
    $y = $area.Top
    for ($i = 0; $i -lt 3; $i++) {
        [Demo.Native+RECT]$outer = New-Object Demo.Native+RECT
        [void][Demo.Native]::GetWindowRect($script:Hwnd, [ref]$outer)
        $frame = [Demo.Native]::FrameRect($script:Hwnd)
        $padL = $frame.Left - $outer.Left; $padT = $frame.Top - $outer.Top
        $padR = $outer.Right - $frame.Right; $padB = $outer.Bottom - $frame.Bottom
        [void][Demo.Native]::SetWindowPos($script:Hwnd, [IntPtr]::Zero, $x - $padL, $y - $padT,
            $pw + $padL + $padR, $ph + $padT + $padB, 0x0040)
        Start-Sleep -Milliseconds 300
    }
}

function Stop-DemoApp {
    if ($script:App -and -not $script:App.HasExited) {
        [void]$script:App.CloseMainWindow()
        if (-not $script:App.WaitForExit(10000)) {
            # 저장할지 묻는 창이 떴으면 [아니요]로 닫는다(데모는 스냅숏으로 상태를 관리한다).
            $no = Find-UiElement -Name '아니요' -TimeoutSec 2 -Root ([System.Windows.Automation.AutomationElement]::RootElement) -NoThrow
            if ($no) { Invoke-UiPattern $no }
            if (-not $script:App.WaitForExit(10000)) { $script:App.Kill(); $script:App.WaitForExit() }
        }
    }
    Remove-Item -LiteralPath $script:PidFile -ErrorAction SilentlyContinue
    $script:App = $null
    $script:Hwnd = [IntPtr]::Zero
}

function Set-DemoFocus {
    [void][Demo.Native]::SetForegroundWindow($script:Hwnd)
    Start-Sleep -Milliseconds 100
}

function Assert-DemoForeground {
    $fg = [Demo.Native]::GetForegroundWindow()
    if ($fg -eq $script:Hwnd) { return }
    # 손글이 띄운 대화 상자(파일 열기·저장, 메시지)는 같은 프로세스 소속이라 괜찮다.
    $procId = 0
    $el = [System.Windows.Automation.AutomationElement]::FromHandle($fg)
    if ($el) { $procId = $el.Current.ProcessId }
    if ($procId -ne $script:App.Id) { throw "손글이 아닌 창이 맨 앞에 있습니다: '$($el.Current.Name)'" }
}

function Get-WindowOrigin {
    $r = [Demo.Native]::FrameRect($script:Hwnd)
    [pscustomobject]@{ X = $r.Left; Y = $r.Top }
}

# ---- UI Automation ----

function Get-DemoRoot { [System.Windows.Automation.AutomationElement]::FromHandle($script:Hwnd) }

function Find-UiElement {
    <# 이름(화면에 보이는 글자)으로 요소를 찾는다. 같은 이름이 여럿이면 -Index로 고른다. #>
    param(
        [string]$Name,
        [string]$ControlType,
        [string]$AutomationId,
        [int]$Index = 0,
        [double]$TimeoutSec = 10,
        [System.Windows.Automation.AutomationElement]$Root,
        [switch]$Contains,
        [switch]$NoThrow,
        # 스크롤 밖에 있어 화면에 안 보이는 요소도 찾는다(Show-UiElement로 굴려 올 때).
        [switch]$IncludeOffscreen
    )
    $A = [System.Windows.Automation.AutomationElement]
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        $scope = if ($Root) { $Root } else { Get-DemoRoot }
        $all = $scope.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        $hits = @(foreach ($e in $all) {
            try { $c = $e.Current } catch { continue }
            if ($Name) {
                $ok = if ($Contains) { $c.Name -and $c.Name.Contains($Name) } else { $c.Name -eq $Name }
                if (-not $ok) { continue }
            }
            if ($AutomationId -and $c.AutomationId -ne $AutomationId) { continue }
            if ($ControlType -and $c.ControlType.ProgrammaticName -ne "ControlType.$ControlType") { continue }
            if ($c.IsOffscreen -and -not $IncludeOffscreen) { continue }
            $e
        })
        if ($hits.Count -gt $Index) { return $hits[$Index] }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    if ($NoThrow) { return $null }
    throw "화면에서 '$Name$AutomationId'$(if ($ControlType) { " ($ControlType)" })을(를) 찾지 못했습니다."
}

function Find-UiNear {
    <#
    이름 없는 칸(글 칸·콤보 상자 등)을 옆의 글자로 찾는다. -Label 글자와 같은 줄에서 가장 가까운 -ControlType 요소.
    -Direction Left면 글자 왼쪽, Right면 오른쪽, Below면 아래 요소만 본다.
    #>
    param(
        [Parameter(Mandatory)][string]$Label,
        [Parameter(Mandatory)][string]$ControlType,
        [ValidateSet('Any', 'Left', 'Right', 'Below')][string]$Direction = 'Any',
        [int]$LabelIndex = 0,
        [double]$TimeoutSec = 10
    )
    $l = Find-UiElement -Name $Label -Index $LabelIndex -TimeoutSec $TimeoutSec
    $lr = $l.Current.BoundingRectangle
    $ly = $lr.Y + $lr.Height / 2
    $all = (Get-DemoRoot).FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::($ControlType)))
    $best = $null; $bestD = [double]::MaxValue
    foreach ($e in $all) {
        $c = $e.Current
        if ($c.IsOffscreen) { continue }
        $r = $c.BoundingRectangle
        $cy = $r.Y + $r.Height / 2
        switch ($Direction) {
            'Left' { if ($r.Right -gt $lr.Left + 2 -or [Math]::Abs($cy - $ly) -gt 20) { continue } }
            'Right' { if ($r.Left -lt $lr.Right - 2 -or [Math]::Abs($cy - $ly) -gt 20) { continue } }
            'Below' { if ($r.Top -lt $lr.Bottom - 2) { continue } }
        }
        $dx = [Math]::Max(0, [Math]::Max($r.Left - $lr.Right, $lr.Left - $r.Right))
        $dy = [Math]::Abs($cy - $ly)
        $d = $dx + 3 * $dy
        if ($d -lt $bestD) { $bestD = $d; $best = $e }
    }
    if (-not $best) { throw "'$Label' 옆에서 $ControlType 요소를 찾지 못했습니다." }
    $best
}

function Show-UiElement {
    <#
    요소가 화면 안쪽(본문 스크롤 영역)에 보일 때까지 마우스 휠로 본문을 굴린다. 다시 찾은 요소를 돌려준다.
    -Find는 요소를 새로 찾는 scriptblock(스크롤하면 좌표가 바뀌므로).
    #>
    param([Parameter(Mandatory)][scriptblock]$Find, [string]$PaneId = 'Scroll', [int]$MaxTries = 20,
        # Gutter: 본문 오른쪽 여백에서 굴려 본문 전체를 움직인다(확대한 스캔 안쪽이 굴러가지 않게).
        # Center: 본문 가운데에서 굴려 그 자리의 안쪽 목록을 움직인다(3단계 제출 건 목록).
        [ValidateSet('Gutter', 'Center')][string]$WheelAt = 'Gutter')
    $pane = Find-UiElement -AutomationId $PaneId
    $pr = $pane.Current.BoundingRectangle
    $win = [Demo.Native]::FrameRect($script:Hwnd)
    $top = $pr.Top + 30
    $bottom = [Math]::Min($pr.Bottom, $win.Bottom) - 90
    $cy = [int]($pr.Top + ($bottom - $pr.Top) / 2)
    $cx = if ($WheelAt -eq 'Center') { [int]($pr.Left + $pr.Width / 2) } else { [int]($pr.Right - 35 * $script:Scale) }
    for ($i = 0; $i -le $MaxTries; $i++) {
        # 목록이 가상화돼 있으면 굴려야 요소가 생긴다. 못 찾으면 아래로 굴리고 다시 찾는다.
        $e = $null
        try { $e = & $Find } catch { $e = $null }
        if (-not $e) { Invoke-DemoWheel -X $cx -Y $cy -Notches -2; continue }
        $r = $e.Current.BoundingRectangle
        if ($r.Top -ge $top -and $r.Bottom -le $bottom) { return $e }
        if ($r.Height -gt ($bottom - $top) -and $r.Top -lt $bottom -and $r.Top -ge $top - 5) { return $e }
        $n = if ($r.Bottom -gt $bottom) { -1 } else { 1 }
        Invoke-DemoWheel -X $cx -Y $cy -Notches $n
    }
    throw '요소를 화면 안으로 굴려 오지 못했습니다.'
}

function Get-UiCenter {
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Element)
    $r = $Element.Current.BoundingRectangle
    [pscustomobject]@{ X = [int]($r.X + $r.Width / 2); Y = [int]($r.Y + $r.Height / 2); Rect = $r }
}

function Invoke-UiPattern {
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Element)
    $p = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke(); return }
    throw "'$($Element.Current.Name)'은(는) 누를 수 없는 요소입니다."
}

function Get-UiTreeText {
    <# 화면 요소 목록(대본을 짤 때 버튼 이름을 확인하는 용도). #>
    param([System.Windows.Automation.AutomationElement]$Root)
    $scope = if ($Root) { $Root } else { Get-DemoRoot }
    $all = $scope.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) {
        try { $c = $e.Current } catch { continue }
        if ($c.IsOffscreen) { continue }
        $r = $c.BoundingRectangle
        '{0,-12} {1,-40} [{2}] {3:0},{4:0} {5:0}x{6:0}' -f $c.ControlType.ProgrammaticName.Replace('ControlType.', ''), $c.Name, $c.AutomationId, $r.X, $r.Y, $r.Width, $r.Height
    }
}

# ---- 이벤트 로그 ----

function Write-DemoEvent {
    param([Parameter(Mandatory)][string]$Kind, [int]$X = -1, [int]$Y = -1, [int]$X2 = -1, [int]$Y2 = -1, [int]$W = 0, [int]$H = 0, [string]$Text, [int]$HoldMs = 0,
        [double]$At = -1, [double]$Lead = -1)
    if (-not $script:EventsPath) { return }
    # 좌표는 영상(1440×816) 기준으로 바꿔 적는다. 녹화 범위는 시작할 때 고정되므로 그때의 창 원점을 쓴다.
    $o = if ($script:RecOrigin) { $script:RecOrigin } else { Get-WindowOrigin }
    $k = $script:Scale
    $t = if ($At -ge 0) { $At } else { $script:Clock.Elapsed.TotalSeconds }
    $e = [ordered]@{ t = [Math]::Round($t, 3); kind = $Kind }
    if ($X -ge 0) { $e.x = [int](($X - $o.X) / $k); $e.y = [int](($Y - $o.Y) / $k) }
    if ($X2 -ge 0) { $e.x2 = [int](($X2 - $o.X) / $k); $e.y2 = [int](($Y2 - $o.Y) / $k) }
    if ($W -gt 0) { $e.w = [int]($W / $k); $e.h = [int]($H / $k) }
    if ($Text) { $e.text = $Text }
    if ($HoldMs -gt 0) { $e.hold = $HoldMs / 1000.0 }
    if ($Lead -ge 0) { $e.lead = $Lead }
    if ($Kind -eq 'click') { $script:LastClickT = $e.t }
    Add-Content -LiteralPath $script:EventsPath -Value ($e | ConvertTo-Json -Compress) -Encoding UTF8
}

function Add-Caption {
    <# 자막을 띄운다. 다음 자막이 나올 때까지 보인다. -HoldMs만큼 기다린 뒤 돌아온다. #>
    param([Parameter(Mandatory)][string]$Text, [int]$HoldMs = 2500)
    Write-DemoEvent -Kind caption -Text $Text
    Start-Sleep -Milliseconds $HoldMs
}

function Add-Mask {
    <#
    영상에서 가릴 사각형(화면 좌표)을 지금부터 -DurationSec 동안(0이면 끝까지) 남긴다.
    -At(Get-DemoLastClick 값)을 주면 그 시각부터 가린다. 글자가 나타난 뒤에야 자리를 알 수 있을 때 쓴다.
    -Lead: 후처리에서 몇 초 앞당겨 덮기 시작할지(기본 1초). 화면이 통째로 바뀌는 순간에 맞출 때 줄인다.
    #>
    param([Parameter(Mandatory)]$Rect, [double]$DurationSec = 0, [double]$At = -1, [double]$Lead = -1)
    Write-DemoEvent -Kind mask -X ([int]$Rect.X) -Y ([int]$Rect.Y) -W ([int]$Rect.Width) -H ([int]$Rect.Height) -HoldMs ([int]($DurationSec * 1000)) -At $At -Lead $Lead
}

function Get-DemoTime {
    <# 녹화 시작부터 지난 초. #>
    $script:Clock.Elapsed.TotalSeconds
}

function Get-DemoLastClick {
    <# 마지막으로 누른 시각(녹화 시작부터 지난 초). 쪽을 바꾼 순간을 Add-Mask -At에 넘길 때 쓴다. #>
    $script:LastClickT
}

function Add-Speedup {
    <# 지금부터 Stop-Speedup까지를 후처리에서 빠르게 돌린다. #>
    Write-DemoEvent -Kind speedup_start
}
function Stop-Speedup { Write-DemoEvent -Kind speedup_end }

# ---- 마우스·키보드 ----

function Move-MouseSmooth {
    param([Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, [int]$DurationMs = 600)
    $p = New-Object Demo.Native+POINT
    [void][Demo.Native]::GetCursorPos([ref]$p)
    $steps = 30
    for ($i = 1; $i -le $steps; $i++) {
        $t = $i / $steps
        $e = if ($t -lt 0.5) { 2 * $t * $t } else { 1 - [Math]::Pow(-2 * $t + 2, 2) / 2 }
        [void][Demo.Native]::SetCursorPos([int]($p.X + ($X - $p.X) * $e), [int]($p.Y + ($Y - $p.Y) * $e))
        Start-Sleep -Milliseconds ([int]($DurationMs / $steps))
    }
}

function Resolve-Point {
    param($Element, [int]$X = -1, [int]$Y = -1)
    if ($Element) { $c = Get-UiCenter $Element; return @($c.X, $c.Y) }
    if ($X -lt 0) { throw '누를 요소나 좌표를 주세요.' }
    @($X, $Y)
}

function Invoke-DemoClick {
    param(
        [System.Windows.Automation.AutomationElement]$Element,
        [int]$X = -1, [int]$Y = -1,
        [switch]$Right, [switch]$Double,
        [string]$Caption, [int]$CaptionHoldMs = 0
    )
    Assert-DemoForeground
    if ($Caption) { Write-DemoEvent -Kind caption -Text $Caption }
    $px, $py = Resolve-Point $Element $X $Y
    Move-MouseSmooth $px $py
    Start-Sleep -Milliseconds 300
    $down, $up = if ($Right) { 0x0008, 0x0010 } else { 0x0002, 0x0004 }
    Write-DemoEvent -Kind click -X $px -Y $py
    $times = if ($Double) { 2 } else { 1 }
    for ($i = 0; $i -lt $times; $i++) {
        [Demo.Native]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
        [Demo.Native]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
    }
    Start-Sleep -Milliseconds ([Math]::Max(500, $CaptionHoldMs))
}

function Invoke-DemoDrag {
    param([Parameter(Mandatory)][int]$FromX, [Parameter(Mandatory)][int]$FromY, [Parameter(Mandatory)][int]$ToX, [Parameter(Mandatory)][int]$ToY,
        [switch]$Right, [string]$Caption, [int]$DurationMs = 900)
    Assert-DemoForeground
    if ($Caption) { Write-DemoEvent -Kind caption -Text $Caption }
    Move-MouseSmooth $FromX $FromY
    Start-Sleep -Milliseconds 250
    $down, $up = if ($Right) { 0x0008, 0x0010 } else { 0x0002, 0x0004 }
    Write-DemoEvent -Kind drag -X $FromX -Y $FromY -X2 $ToX -Y2 $ToY
    [Demo.Native]::mouse_event($down, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    Move-MouseSmooth $ToX $ToY -DurationMs $DurationMs
    Start-Sleep -Milliseconds 120
    [Demo.Native]::mouse_event($up, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}

function Invoke-DemoWheel {
    <# 마우스 휠. -Ctrl이면 Ctrl을 누른 채 돌린다(확대). Notches가 양수면 위로. #>
    param([Parameter(Mandatory)][int]$X, [Parameter(Mandatory)][int]$Y, [int]$Notches = 1, [switch]$Ctrl, [string]$Caption)
    Assert-DemoForeground
    if ($Caption) { Write-DemoEvent -Kind caption -Text $Caption }
    Move-MouseSmooth $X $Y
    if ($Ctrl) { [Demo.Native]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero) }
    $n = [Math]::Abs($Notches); $d = if ($Notches -gt 0) { 120 } else { -120 }
    for ($i = 0; $i -lt $n; $i++) {
        [Demo.Native]::mouse_event(0x0800, 0, 0, $d, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 250
    }
    if ($Ctrl) { [Demo.Native]::keybd_event(0x11, 0, 2, [UIntPtr]::Zero) }
    Start-Sleep -Milliseconds 400
}

function Send-DemoText {
    param([Parameter(Mandatory)][string]$Text, [string]$Caption, [int]$PerCharMs = 60)
    Assert-DemoForeground
    if ($Caption) { Write-DemoEvent -Kind caption -Text $Caption }
    Write-DemoEvent -Kind type -Text $Text
    foreach ($c in $Text.ToCharArray()) { [Demo.Native]::TypeChar($c); Start-Sleep -Milliseconds $PerCharMs }
    Start-Sleep -Milliseconds 300
}

function Send-DemoKey {
    <# 가상 키 하나(예: 0x0D Enter, 0x09 Tab, 0x1B Esc). -Ctrl이면 Ctrl과 함께. #>
    param([Parameter(Mandatory)][byte]$Vk, [switch]$Ctrl)
    Assert-DemoForeground
    if ($Ctrl) { [Demo.Native]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero) }
    [Demo.Native]::keybd_event($Vk, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 50
    [Demo.Native]::keybd_event($Vk, 0, 2, [UIntPtr]::Zero)
    if ($Ctrl) { [Demo.Native]::keybd_event(0x11, 0, 2, [UIntPtr]::Zero) }
    Start-Sleep -Milliseconds 400
}

function Clear-AndType {
    <# 글 칸을 눌러 내용을 모두 지우고 새로 적는다. #>
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Element, [Parameter(Mandatory)][string]$Text, [string]$Caption)
    Invoke-DemoClick -Element $Element -Caption $Caption
    Send-DemoKey 0x41 -Ctrl
    Send-DemoKey 0x2E
    Send-DemoText $Text
}

# ---- 녹화 ----

function Start-ClipRecording {
    param([Parameter(Mandatory)][string]$Name)
    if ($script:Recorder) { throw "이미 '$($script:ClipName)'을(를) 녹화 중입니다." }
    Test-DemoReady
    Set-DemoFocus
    $raw = Join-Path $script:OutRoot 'raw'
    New-Item -ItemType Directory -Force $raw | Out-Null
    $video = Join-Path $raw "$Name.mp4"
    $script:EventsPath = Join-Path $raw "$Name.events.jsonl"
    Remove-Item -LiteralPath $video, $script:EventsPath, (Join-Path $raw "$Name.ok") -ErrorAction SilentlyContinue
    $o = Get-WindowOrigin
    $script:RecOrigin = $o
    $pw, $ph = Get-PhysicalSize
    $ffArgs = @('-hide_banner', '-loglevel', 'error', '-y', '-f', 'gdigrab', '-framerate', '30', '-draw_mouse', '1',
        '-offset_x', $o.X, '-offset_y', $o.Y, '-video_size', "${pw}x${ph}", '-i', 'desktop',
        '-vf', "scale=$($script:Width):$($script:Height):flags=lanczos", '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '18', '-pix_fmt', 'yuv420p', $video)
    $psi = [System.Diagnostics.ProcessStartInfo]::new((Get-Command ffmpeg).Source, ($ffArgs -join ' '))
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.CreateNoWindow = $true
    $script:Recorder = [System.Diagnostics.Process]::Start($psi)
    # 파일이 생기는 순간(첫 프레임을 쓴 때)을 영상 0초로 본다.
    $deadline = (Get-Date).AddSeconds(10)
    while (-not (Test-Path -LiteralPath $video) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 20 }
    if (-not (Test-Path -LiteralPath $video)) { throw 'ffmpeg가 녹화를 시작하지 못했습니다.' }
    $script:Clock = [System.Diagnostics.Stopwatch]::StartNew()
    $script:ClipName = $Name
    Set-Content -LiteralPath $script:EventsPath -Value $null -Encoding UTF8
    Start-Sleep -Milliseconds 800
}

function Stop-ClipRecording {
    if (-not $script:Recorder) { return }
    Start-Sleep -Milliseconds 1200
    Write-DemoEvent -Kind end
    $script:Recorder.StandardInput.Write('q')
    $script:Recorder.StandardInput.Close()
    if (-not $script:Recorder.WaitForExit(30000)) { $script:Recorder.Kill() }
    $script:Recorder = $null
    $script:EventsPath = $null
    $script:ClipName = $null
    $script:RecOrigin = $null
}

# ---- 스냅숏 ----

function Save-DemoSnapshot {
    <# 앱을 끈 상태에서 데이터 폴더를 통째로 복사한다. #>
    param([Parameter(Mandatory)][string]$Name)
    if ($script:App) { throw '스냅숏은 앱을 끈 뒤에 저장합니다.' }
    Assert-DemoPath $script:DataDir
    $dst = Join-Path $script:OutRoot "snapshots\$Name"
    robocopy $script:DataDir $dst /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "스냅숏 '$Name' 저장 실패(robocopy $LASTEXITCODE)" }
}

function Restore-DemoSnapshot {
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$DataDir, [string]$NeededBy)
    # robocopy /MIR는 대상 폴더를 스냅숏과 똑같이 맞추며 나머지를 지운다. 데모 루트 밖이면 복사 전에 멈춘다.
    Assert-DemoPath $DataDir
    $src = Join-Path $script:OutRoot "snapshots\$Name"
    if (-not (Test-Path -LiteralPath $src)) { throw "시작 스냅숏 '$Name'이 없습니다. 앞 단계$(if ($NeededBy) { "($NeededBy)" })를 먼저 찍으세요." }
    Assert-RealAppClosed
    $script:DataDir = $DataDir
    robocopy $src $DataDir /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "스냅숏 '$Name' 복원 실패(robocopy $LASTEXITCODE)" }
}

function Repair-ExitCode { $global:LASTEXITCODE = 0 }

# ---- 대본에서 자주 쓰는 동작 ----

function Invoke-DemoButton {
    <# 이름으로 버튼을 찾아 화면 안으로 굴려 온 뒤 누른다. #>
    param([Parameter(Mandatory)][string]$Name, [switch]$Contains, [int]$Index = 0, [string]$Caption, [int]$CaptionHoldMs = 0)
    $find = { Find-UiElement -Name $Name -Contains:$Contains -Index $Index -ControlType Button }.GetNewClosure()
    $b = Show-UiElement $find
    Invoke-DemoClick -Element $b -Caption $Caption -CaptionHoldMs $CaptionHoldMs
}

function Open-DemoPage {
    <# 화면 위쪽 단계 바에서 N번째(1부터) 쪽을 누른다. #>
    param([Parameter(Mandatory)][int]$Number, [string]$Caption, [int]$CaptionHoldMs = 0)
    Invoke-DemoClick -Element (Find-UiElement -AutomationId 'Pill' -Index ($Number - 1)) -Caption $Caption -CaptionHoldMs $CaptionHoldMs
    Start-Sleep -Milliseconds 600
}

function Select-DemoComboItem {
    <# 콤보 상자를 열고 항목을 고른다. 항목 이름이 'Label = 반 }'처럼 길면 -Contains. #>
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Combo, [Parameter(Mandatory)][string]$Item,
        [switch]$Contains, [string]$Caption)
    Invoke-DemoClick -Element $Combo -Caption $Caption
    $it = Find-UiElement -Root ([System.Windows.Automation.AutomationElement]::RootElement) -Name $Item -Contains:$Contains -ControlType ListItem
    Invoke-DemoClick -Element $it
}

function Get-UiCount {
    <# 화면에 보이는 같은 이름 요소의 수(마지막 것을 고를 때 -Index로). #>
    param([Parameter(Mandatory)][string]$Name, [string]$ControlType)
    $n = 0
    while (Find-UiElement -Name $Name -ControlType $ControlType -Index $n -TimeoutSec 0 -NoThrow) { $n++ }
    $n
}

function Invoke-DemoHover {
    <# 누르지 않고 마우스만 올려 두며 자막을 띄운다. #>
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Element, [string]$Caption, [int]$HoldMs = 3000)
    if ($Caption) { Write-DemoEvent -Kind caption -Text $Caption }
    $c = Get-UiCenter $Element
    Move-MouseSmooth $c.X $c.Y
    Start-Sleep -Milliseconds $HoldMs
}

function Wait-UiElement {
    <# 오래 걸리는 작업이 끝날 때까지(그 글자가 보일 때까지) 기다린다. #>
    param([Parameter(Mandatory)][string]$Name, [switch]$Contains, [double]$TimeoutSec = 120)
    [void](Find-UiElement -Name $Name -Contains:$Contains -TimeoutSec $TimeoutSec)
}

function Select-DemoAssignment {
    <# 오른쪽 위 '과제' 칸에서 데모 과제를 고른다. #>
    param([string]$Caption, [string]$Name = '식물 관찰 학습지')
    $combo = Find-UiNear -Label '과제' -ControlType ComboBox -Direction Right
    Select-DemoComboItem -Combo $combo -Item $Name -Contains -Caption $Caption
    Start-Sleep -Milliseconds 800
}

function Wait-UiText {
    <# 화면 글자 중 -Pattern(정규식)에 맞는 것이 나올 때까지 기다린다. 맞은 글자를 돌려준다. #>
    param([Parameter(Mandatory)][string]$Pattern, [double]$TimeoutSec = 900)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $cond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    do {
        foreach ($e in (Get-DemoRoot).FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
            try { $n = $e.Current.Name } catch { continue }
            if ($n -match $Pattern) { return $n }
        }
        Start-Sleep -Seconds 2
    } while ((Get-Date) -lt $deadline)
    throw "'$Pattern' 글자가 ${TimeoutSec}초 안에 나오지 않았습니다."
}

function Get-PagePoint {
    <# 스캔 그림(PageImage) 위의 비율 좌표를 화면 좌표로. #>
    param([Parameter(Mandatory)][double]$Nx, [Parameter(Mandatory)][double]$Ny)
    $r = (Find-UiElement -AutomationId 'PageImage').Current.BoundingRectangle
    [pscustomobject]@{ X = [int]($r.X + $r.Width * $Nx); Y = [int]($r.Y + $r.Height * $Ny) }
}

function Invoke-DemoBox {
    <# 스캔 위에 (X1,Y1)-(X2,Y2) 비율 사각형을 끌어 그린다. #>
    param([double]$X1, [double]$Y1, [double]$X2, [double]$Y2, [string]$Caption)
    [void](Show-UiElement { Find-UiElement -AutomationId 'View' -TimeoutSec 1 })
    $a = Get-PagePoint $X1 $Y1; $b = Get-PagePoint $X2 $Y2
    $v = (Find-UiElement -AutomationId 'View').Current.BoundingRectangle
    foreach ($p in $a, $b) {
        if ($p.X -lt $v.Left -or $p.X -gt $v.Right -or $p.Y -lt $v.Top -or $p.Y -gt $v.Bottom) { throw '그릴 자리가 스캔 보기 밖에 있습니다.' }
    }
    Invoke-DemoDrag -FromX $a.X -FromY $a.Y -ToX $b.X -ToY $b.Y -Caption $Caption
}

# ---- 파일 대화 상자 ----
# 손글의 열기·저장 창은 처음 폴더를 정하지 않아, Windows가 기억한 마지막 폴더(교사의 실제 자료 폴더)로 열린다.
# 녹화 전에 그 기억을 백업하고, 데모 자료 폴더로 한 번 열어 두어 녹화 중에는 데모 폴더로 열리게 한다. 끝나면 백업으로 되돌린다.

$script:DialogKey = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32'

function Backup-DialogHistory {
    <#
    백업이 이미 있으면 새로 뜨지 않는다: 지난 실행이 복원 전에 멈췄다는 뜻이라 지금 키는 이미 데모 폴더로 바뀌어 있고,
    남은 백업이 교사의 원래 기록이다. 백업 파일에는 실제 폴더 경로가 들어 있으니 나누지 않는다.
    #>
    param([string]$Key = $script:DialogKey, [string]$BackupPath = (Join-Path $script:OutRoot 'comdlg32-backup.reg'))
    if (Test-Path -LiteralPath $BackupPath) { return }
    New-Item -ItemType Directory -Force (Split-Path $BackupPath) | Out-Null
    & reg.exe export $Key $BackupPath /y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw '파일 대화 상자 기록을 백업하지 못했습니다.' }
}

function Restore-DialogHistory {
    <#
    키를 지우지 않고 백업을 덮어쓴다: 백업에 있던 값은 원래대로 돌아오고, 녹화 중 다른 앱이 더한 값은 남는다.
    백업이 레지스트리 내보내기 파일이 아니면 아무것도 바꾸지 않고 멈춘다.
    #>
    param([string]$Key = $script:DialogKey, [string]$BackupPath = (Join-Path $script:OutRoot 'comdlg32-backup.reg'))
    if (-not (Test-Path -LiteralPath $BackupPath)) { return }
    $head = Get-Content -LiteralPath $BackupPath -TotalCount 1
    if ($head -notmatch '^Windows Registry Editor Version 5\.00') { throw "백업이 레지스트리 내보내기 파일이 아니라 되돌리지 않았습니다: $BackupPath" }
    # reg.exe는 성공 메시지도 stderr로 내보내 PowerShell 5.1이 오류로 바꾼다. cmd 안에서 버리고 종료 코드만 본다.
    & cmd.exe /c "reg import `"$BackupPath`" >nul 2>nul"
    if ($LASTEXITCODE -ne 0) { throw "파일 대화 상자 기록을 되돌리지 못했습니다. 백업은 남겨 둡니다: $BackupPath" }
    Remove-Item -LiteralPath $BackupPath
}

function Get-DemoDialog {
    <# 손글이 띄운 열기·저장 창. #>
    param([double]$TimeoutSec = 10)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    do {
        $fg = [Demo.Native]::GetForegroundWindow()
        if ($fg -ne $script:Hwnd -and $fg -ne [IntPtr]::Zero) {
            $d = [System.Windows.Automation.AutomationElement]::FromHandle($fg)
            if ($d -and $d.Current.ProcessId -eq $script:App.Id) { return $d }
        }
        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)
    throw '파일 대화 상자가 뜨지 않았습니다.'
}

function Assert-DialogInDemoFolder {
    <# 대화 상자가 데모 자료 폴더에서 열렸는지 본다(교사 폴더가 영상에 나오면 안 됨). #>
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Dialog)
    # 주소 표시줄의 이름이 '주소: <폴더>'다(열기 창은 컨트롤 ID 1001, 저장 창은 다른 ID).
    $where = ''
    $deadline = (Get-Date).AddSeconds(3)
    do {
        foreach ($e in $Dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            try { $n = $e.Current.Name } catch { continue }
            if ($n -like '주소: *') { $where = $n.Substring(4); break }
        }
        if ($where) { break }
        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)
    if (-not $where.TrimEnd('').EndsWith($script:DemoSourceDir, [StringComparison]::OrdinalIgnoreCase)) {
        Send-DemoKey 0x1B
        throw "대화 상자가 데모 자료 폴더가 아닌 곳에서 열렸습니다. Set-DialogFolder를 먼저 실행하세요."
    }
}

function Select-DialogFile {
    <# 열기·저장 창의 '파일 이름' 칸에 이름을 적고 Enter. #>
    param([Parameter(Mandatory)][string]$FileName, [string]$Caption, [switch]$Unchecked)
    $d = Get-DemoDialog
    if (-not $Unchecked) { Assert-DialogInDemoFolder $d }
    # 파일 이름 칸: 열기 창은 컨트롤 ID 1148, 저장 창은 1001(글 칸). 처음부터 이 칸에 커서가 있다.
    $box = Find-UiElement -Root $d -AutomationId '1148' -TimeoutSec 2 -NoThrow
    if (-not $box) {
        for ($i = 0; $i -lt 5 -and -not $box; $i++) {
            $c = Find-UiElement -Root $d -AutomationId '1001' -Index $i -TimeoutSec 1 -NoThrow
            if (-not $c) { break }
            if ($c.Current.Name -notlike '주소: *') { $box = $c }
        }
        if (-not $box) { throw '파일 이름 칸을 찾지 못했습니다.' }
    }
    Invoke-DemoClick -Element $box -Caption $Caption
    Send-DemoKey 0x41 -Ctrl
    Send-DemoText $FileName -PerCharMs 40
    Send-DemoKey 0x0D
    Start-Sleep -Milliseconds 800
}

function Set-DialogFolder {
    <#
    녹화 밖에서: 1단계 '명단 XLSX 가져오기' 창을 열어 데모 자료 폴더의 명단을 한 번 고른다.
    이후 손글의 열기·저장 창은 데모 자료 폴더에서 열린다. 앱 상태는 바뀌므로 부른 뒤에는 스냅숏을 다시 복원한다.
    #>
    Backup-DialogHistory
    Open-DemoStep 1
    for ($i = 0; $i -lt 3; $i++) {
        $next = Find-UiElement -Name '다음: ' -Contains -ControlType Button -TimeoutSec 2 -NoThrow
        if (Find-UiElement -Name '명단 XLSX 가져오기' -ControlType Button -TimeoutSec 1 -NoThrow) { break }
        if ($next) { Invoke-UiPattern $next; Start-Sleep -Milliseconds 500 }
    }
    Invoke-DemoClick -Element (Find-UiElement -Name '명단 XLSX 가져오기' -ControlType Button)
    Select-DialogFile -FileName (Join-Path $script:DemoSourceDir '명단.xlsx') -Unchecked
}

function Save-DemoScreenshot {
    <# 손글 창 자리를 1440×900 PNG 한 장으로 저장한다(대본 확인용). #>
    param([Parameter(Mandatory)][string]$Path)
    $o = Get-WindowOrigin
    $pw, $ph = Get-PhysicalSize
    & ffmpeg -hide_banner -loglevel error -y -f gdigrab -offset_x $o.X -offset_y $o.Y -video_size "${pw}x${ph}" -i desktop `
        -frames:v 1 -vf "scale=$($script:Width):$($script:Height):flags=lanczos" $Path
    if ($LASTEXITCODE -ne 0) { throw "화면 저장 실패: $Path" }
}

# ---- 단계 영상 한 편 ----

$script:DemoDataDir = 'C:\손글데모\data'
$script:DemoSourceDir = 'C:\손글데모자료'

function Get-DemoSourceDir { $script:DemoSourceDir }

function Get-DemoExe {
    $dir = Get-ChildItem -LiteralPath (Join-Path $script:RepoRoot 'artifacts') -Directory -Filter 'Songeul-*-win-x64' |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $dir) { throw 'artifacts에 Songeul-<버전>-win-x64 패키지가 없습니다. scripts/package.ps1을 먼저 실행하세요.' }
    Join-Path $dir.FullName 'Songeul.exe'
}

function Connect-DemoApp {
    <#
    이미 떠 있는 데모 손글에 다시 붙는다(대본을 짤 때 탐색용).
    Start-DemoApp이 남긴 PID의 프로세스에만 붙는다. 평소 쓰는 손글에 붙어 실제 자료를 바꾸지 않게 한다.
    #>
    param([string]$PidFile = $script:PidFile)
    if (-not (Test-Path -LiteralPath $PidFile)) { throw "데모가 띄운 손글이 없습니다(PID 파일 없음: $PidFile)." }
    $id = [int](Get-Content -LiteralPath $PidFile -TotalCount 1)
    $p = Get-Process -Id $id -ErrorAction SilentlyContinue
    if (-not $p -or $p.ProcessName -ne 'Songeul') { throw "데모가 띄운 손글(PID $id)이 실행 중이 아닙니다." }
    $script:App = $p
    $script:Hwnd = $p.MainWindowHandle
    $script:DataDir = $script:DemoDataDir
    $script:Scale = [Demo.Native]::GetDpiForWindow($script:Hwnd) / 96.0
}

function Open-DemoStep {
    <# 왼쪽 메뉴에서 N단계를 연다. #>
    param([Parameter(Mandatory)][int]$Number, [string]$Caption)
    $item = Find-UiElement -Name "Number = $Number," -ControlType ListItem -Contains
    Invoke-DemoClick -Element $item -Caption $Caption
}

function Invoke-DemoClip {
    <#
    영상 한 편: 시작 스냅숏 복원 → 손글 실행 → (녹화 전) 준비 → 녹화 → 대본 → 녹화 끝 → 손글 종료 → 다음 스냅숏 저장.
    #>
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$From,
        [Parameter(Mandatory)][string]$To,
        [Parameter(Mandatory)][int]$Step,
        [Parameter(Mandatory)][scriptblock]$Script,
        [scriptblock]$Prepare,
        # 3단계부터는 오른쪽 위 '과제' 칸에서 과제를 골라야 한다. 이 스위치가 없으면 녹화 전에 조용히 고른다.
        [switch]$PickAssignmentOnCamera
    )
    Restore-DemoSnapshot -Name $From -DataDir $script:DemoDataDir -NeededBy $Name
    try {
        [void](Start-DemoApp -DataDir $script:DemoDataDir -ExePath (Get-DemoExe))
        $item = Find-UiElement -Name "Number = $Step," -ControlType ListItem -Contains
        Invoke-UiPattern2 $item
        Start-Sleep -Milliseconds 800
        if ($Step -ge 3 -and -not $PickAssignmentOnCamera) { Select-DemoAssignment }
        if ($Prepare) { & $Prepare }
        Start-ClipRecording -Name $Name
        & $Script
        Stop-ClipRecording
        # 끝까지 성공한 녹화만 Render.ps1이 쓴다.
        Set-Content -LiteralPath (Join-Path $script:OutRoot "raw\$Name.ok") -Value (Get-Date -Format o) -Encoding ASCII
    }
    catch {
        Stop-ClipRecording
        throw
    }
    finally {
        Stop-DemoApp
    }
    Save-DemoSnapshot -Name $To
    Repair-ExitCode
}

function Invoke-UiPattern2 {
    <# 녹화 밖에서 조용히 고르거나 누른다(SelectionItem 또는 Invoke). #>
    param([Parameter(Mandatory)][System.Windows.Automation.AutomationElement]$Element)
    $p = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { $p.Select(); return }
    Invoke-UiPattern $Element
}

Export-ModuleMember -Function *-*
