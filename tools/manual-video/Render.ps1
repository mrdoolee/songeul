# 원본 녹화(raw/*.mp4)와 이벤트 로그로 완성 영상을 만든다: 자막, 클릭 표시, 가림, 기다리는 구간 빨리 감기.
# 이어서 안내 카드(엔진 준비, 9단계)와 전체 영상을 만든다.
param(
    # 한 편만 다시 만들 때 이름(예: '04-영역-문항'). 비우면 전부.
    [string]$Only,
    [double]$Speed = 8,
    # 배경 음악 파일(예: Pixabay에서 받은 mp3). 비우면 소리 없이 만든다.
    [string]$Music,
    # 배경 음악 크기(dB). 원곡이 약 -9 LUFS라 -15dB면 약 -24 LUFS로 자막을 읽기에 방해되지 않는다.
    [double]$MusicDb = -15
)
$ErrorActionPreference = 'Stop'
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) {
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
}
Add-Type -AssemblyName System.Drawing

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$out = Join-Path $repo 'artifacts\manual'
$raw = Join-Path $out 'raw'
$work = Join-Path $out 'render'
$silent = Join-Path $work 'silent'   # 소리 없는 완성 영상(전체 영상 이어 붙이기용)
New-Item -ItemType Directory -Force $work, $silent | Out-Null
if ($Music -and -not (Test-Path -LiteralPath $Music)) { throw "배경 음악 파일이 없습니다: $Music" }
$inv = [Globalization.CultureInfo]::InvariantCulture
$W = 1440; $H = 816

$order = @('01-학기-명단', '02-과제-만들기', '03-스캔-가져오기', '04-영역-문항', '05-학생-연결',
    '카드-엔진-준비', '06-답안-OCR', '07-검토-정리', '08-누적-출력', '카드-9단계')

function Invoke-Ffmpeg([string[]]$ArgList, [string]$Cwd = $work) {
    Push-Location $Cwd
    try {
        & ffmpeg -hide_banner -loglevel error -y @ArgList
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg 실패: $($ArgList -join ' ')" }
    }
    finally { Pop-Location }
}

function F([double]$v) { $v.ToString('0.###', $inv) }

. (Join-Path $PSScriptRoot 'RenderLib.ps1')   # Get-AssTime, Get-SpeedCuts

function New-RingImage([string]$Path) {
    $bmp = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $blue = [System.Drawing.Color]::FromArgb(255, 0x25, 0x63, 0xEB)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(70, 0x25, 0x63, 0xEB))), 6, 6, 52, 52)
    $g.DrawEllipse((New-Object System.Drawing.Pen $blue, 5), 6, 6, 52, 52)
    $g.Dispose(); $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

function New-CardImage([string]$Path, [string]$Title, [string[]]$Lines, [string]$Footer) {
    $bmp = New-Object System.Drawing.Bitmap $W, $H
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::FromArgb(255, 0x12, 0x2A, 0x4A))
    $white = [System.Drawing.Brushes]::White
    $soft = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xC9, 0xD6, 0xEA))
    $accent = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x25, 0x63, 0xEB))
    $g.FillRectangle($accent, 120, 150, 10, 64)
    $g.DrawString($Title, (New-Object System.Drawing.Font 'Malgun Gothic', 40, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)), $white, 150, 150)
    $body = New-Object System.Drawing.Font 'Malgun Gothic', 27, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $y = 260
    foreach ($l in $Lines) {
        $rect = New-Object System.Drawing.RectangleF 150, $y, ($W - 300), 200
        $size = $g.MeasureString($l, $body, ($W - 300))
        $g.DrawString($l, $body, $white, $rect)
        $y += [int]$size.Height + 18
    }
    if ($Footer) {
        $small = New-Object System.Drawing.Font 'Malgun Gothic', 22, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
        $g.DrawString($Footer, $small, $soft, (New-Object System.Drawing.RectangleF 150, ($H - 130), ($W - 300), 80))
    }
    $g.Dispose(); $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

function New-Card([string]$Name, [string]$CardFile, [double]$Seconds) {
    # 카드 원본(cards/*.md): 첫 줄 '# 제목', 본문 줄들, '> ' 줄은 아래쪽 작은 글.
    $lines = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot "cards\$CardFile"), [Text.Encoding]::UTF8)
    $title = ($lines | Where-Object { $_ -like '# *' } | Select-Object -First 1).Substring(2)
    $body = @($lines | Where-Object { $_ -and $_ -notlike '#*' -and $_ -notlike '> *' })
    $foot = ($lines | Where-Object { $_ -like '> *' } | ForEach-Object { $_.Substring(2) }) -join ' '
    $png = Join-Path $work "$Name.png"
    New-CardImage $png $title $body $foot
    Invoke-Ffmpeg @('-loop', '1', '-framerate', '30', '-t', (F $Seconds), '-i', $png,
        '-vf', 'format=yuv420p', '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '18', (Join-Path $silent "$Name.mp4"))
}

function Render-Clip([string]$Name) {
    $video = Join-Path $raw "$Name.mp4"
    $events = @(Get-Content -LiteralPath (Join-Path $raw "$Name.events.jsonl") -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
    $end = ($events | Where-Object kind -eq 'end' | Select-Object -Last 1).t
    if (-not $end) { $end = [double](& ffprobe -v error -show_entries format=duration -of csv=p=0 $video) }

    # 자막(ASS): 다음 자막 직전이나 영상 끝까지.
    $caps = @($events | Where-Object kind -eq 'caption')
    $ass = New-Object System.Text.StringBuilder
    [void]$ass.AppendLine('[Script Info]').AppendLine('ScriptType: v4.00+').AppendLine("PlayResX: $W").AppendLine("PlayResY: $H").AppendLine('WrapStyle: 0').AppendLine()
    [void]$ass.AppendLine('[V4+ Styles]')
    [void]$ass.AppendLine('Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding')
    [void]$ass.AppendLine('Style: Cap,Malgun Gothic,28,&H00FFFFFF,&H00FFFFFF,&H00000000,&H3A1A2A4A,1,0,0,0,100,100,0,0,3,14,0,2,120,120,26,1').AppendLine()
    [void]$ass.AppendLine('[Events]').AppendLine('Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text')
    for ($i = 0; $i -lt $caps.Count; $i++) {
        $s = $caps[$i].t; $e = if ($i + 1 -lt $caps.Count) { $caps[$i + 1].t - 0.05 } else { $end }
        $text = $caps[$i].text.Replace('\', '\\').Replace('{', '(').Replace('}', ')')
        [void]$ass.AppendLine("Dialogue: 0,$(Get-AssTime $s),$(Get-AssTime $e),Cap,,0,0,0,,$text")
    }
    $assName = 'current.ass'   # 필터 안에서 경로를 이스케이프하지 않게 작업 폴더의 ASCII 이름으로
    [IO.File]::WriteAllText((Join-Path $work $assName), $ass.ToString(), (New-Object Text.UTF8Encoding $true))

    $ring = Join-Path $work 'ring.png'
    if (-not (Test-Path $ring)) { New-RingImage $ring }

    $f = New-Object System.Text.StringBuilder
    $cur = '0:v'
    $n = 0
    # 가림: 그 자리를 불투명한 띠로 덮는다(흐림은 큰 글자가 비칠 수 있음). 표시 1초 전부터 덮는다.
    foreach ($m in @($events | Where-Object kind -eq 'mask')) {
        $n++
        $until = if ($m.PSObject.Properties['hold'] -and $m.hold -gt 0) { $m.t + $m.hold } else { $end + 1 }
        $lead = if ($m.PSObject.Properties['lead']) { [double]$m.lead } else { 1 }
        [void]$f.AppendLine("[$cur]drawbox=x=$($m.x):y=$($m.y):w=$($m.w):h=$($m.h):color=0xE3E8EF@1:t=fill:enable='between(t,$(F ($m.t - $lead)),$(F $until))'[v$n];")
        $cur = "v$n"
    }
    # 클릭 표시: 누른 자리(끌기는 시작 자리)에 0.6초 동안 파란 원.
    foreach ($c in @($events | Where-Object { $_.kind -in 'click', 'drag' })) {
        $n++
        [void]$f.AppendLine("[$cur][1:v]overlay=$($c.x - 32):$($c.y - 32):enable='between(t,$(F ($c.t - 0.05)),$(F ($c.t + 0.6)))'[v$n];")
        $cur = "v$n"
    }
    $n++
    [void]$f.AppendLine("[$cur]subtitles=$($assName)[v$n];")
    $cur = "v$n"

    # 빨리 감기: speedup_start~speedup_end 구간을 $Speed배로(짝이 안 맞으면 RenderLib가 멈춤).
    $cuts = Get-SpeedCuts -Events $events -End $end -Speed $Speed
    if ($cuts.Count -gt 1) {
        [void]$f.Append("[$cur]split=$($cuts.Count)")
        for ($i = 0; $i -lt $cuts.Count; $i++) { [void]$f.Append("[s$i]") }
        [void]$f.AppendLine(';')
        $parts = ''
        for ($i = 0; $i -lt $cuts.Count; $i++) {
            $a = $cuts[$i]
            [void]$f.AppendLine("[s$i]trim=start=$(F $a[0]):end=$(F $a[1]),setpts=(PTS-STARTPTS)/$(F $a[2])[p$i];")
            $parts += "[p$i]"
        }
        [void]$f.AppendLine("${parts}concat=n=$($cuts.Count):v=1:a=0,fps=30[out]")
    }
    else {
        [void]$f.AppendLine("[$cur]trim=end=$(F ($end + 0.5)),fps=30[out]")
    }
    $script = Join-Path $work 'current.filter.txt'
    [IO.File]::WriteAllText($script, $f.ToString(), (New-Object Text.UTF8Encoding $false))
    Invoke-Ffmpeg @('-i', $video, '-i', $ring, '-/filter_complex', 'current.filter.txt', '-map', '[out]',
        '-c:v', 'libx264', '-preset', 'medium', '-crf', '20', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', (Join-Path $silent "$Name.mp4"))
}

function Add-Music([string]$In, [string]$Dest) {
    <# 소리 없는 영상에 배경 음악을 깐다: 영상 길이에 맞춰 자르고(짧으면 반복), 앞 1.5초·끝 3초는 서서히. 음악이 없으면 그대로 복사. #>
    if (-not $Music) { Copy-Item -LiteralPath $In -Destination $Dest -Force; return }
    $dur = [double](& ffprobe -v error -show_entries format=duration -of csv=p=0 $In)
    $fadeAt = [Math]::Max([double]0, $dur - 3)
    Invoke-Ffmpeg @('-i', $In, '-stream_loop', '-1', '-i', $Music, '-filter_complex',
        "[1:a]atrim=0:$(F $dur),asetpts=PTS-STARTPTS,volume=$(F $MusicDb)dB,afade=t=in:d=1.5,afade=t=out:st=$(F $fadeAt):d=3[a]",
        '-map', '0:v', '-map', '[a]', '-c:v', 'copy', '-c:a', 'aac', '-b:a', '160k', '-t', (F $dur), '-movflags', '+faststart', $Dest)
}

foreach ($name in $order) {
    if ($Only -and $name -ne $Only) { continue }
    Write-Output "== $name"
    switch ($name) {
        '카드-엔진-준비' { New-Card $name 'engine.md' 7 }
        '카드-9단계' { New-Card $name 'step9.md' 8 }
        default {
            # 끝까지 성공한 녹화(.ok 표식)만 쓴다. 중간에 멈춘 녹화는 엉뚱한 화면이 남았을 수 있다.
            if (Test-Path -LiteralPath (Join-Path $raw "$name.ok")) { Render-Clip $name }
            else { Write-Output "   성공한 원본 녹화 없음(.ok 표식 없음): 건너뜀"; continue }
        }
    }
    # 단계별 영상에는 음악을 처음부터 깐다. 카드는 전체 영상에만 들어가므로 소리 없이 둔다.
    $made = Join-Path $silent "$name.mp4"
    if ($name -like '카드-*') { Copy-Item -LiteralPath $made -Destination (Join-Path $out "$name.mp4") -Force }
    else { Add-Music $made (Join-Path $out "$name.mp4") }
}

if (-not $Only) {
    $list = Join-Path $work 'concat.txt'
    $lines = foreach ($name in $order) {
        $p = Join-Path $silent "$name.mp4"
        if (-not (Test-Path -LiteralPath $p)) { throw "전체 영상에 넣을 '$name.mp4'가 없습니다." }
        "file '$($p.Replace('\', '/'))'"
    }
    [IO.File]::WriteAllLines($list, $lines, (New-Object Text.UTF8Encoding $false))
    Invoke-Ffmpeg @('-f', 'concat', '-safe', '0', '-i', $list, '-c:v', 'libx264', '-preset', 'medium', '-crf', '20',
        '-pix_fmt', 'yuv420p', '-movflags', '+faststart', (Join-Path $silent 'full.mp4'))
    # 전체 영상에는 한 곡이 처음부터 끝까지 이어지게 깐다(단계마다 다시 시작하지 않게).
    Add-Music (Join-Path $silent 'full.mp4') (Join-Path $out '손글-사용법-전체.mp4')
    Write-Output '== 손글-사용법-전체.mp4'

    # 목차 페이지: 단계별 영상 + 9단계 안내(영상 없음). 사용 안내도 옆에 둔다.
    $steps = @(
        @('01-학기-명단', 1, '학기 · 명단', '학기를 추가하고 명단 XLSX를 가져와 반영합니다.'),
        @('02-과제-만들기', 2, '과제 만들기', '과제 이름·배정일·학생당 쪽수와 대상 학생을 정하고 저장합니다.'),
        @('03-스캔-가져오기', 3, '스캔 가져오기', '묶음 PDF를 가져오고, 어긋난 묶음과 나중에 찾은 쪽을 바로잡습니다.'),
        @('04-영역-문항', 4, '영역 · 문항', '식별 칸·개인정보 영역을 그리고(확대해서 그리기 포함), 추출할 문항을 정해 저장합니다.'),
        @('05-학생-연결', 5, '학생 연결', '식별 칸을 읽어 학생을 자동으로 연결하고, 남은 건은 찾아서 확정합니다.'),
        @('06-답안-OCR', 6, '답안 OCR', '개인정보 제거본을 확인·승인하고, 엔진 프로그램과 계정을 확인한 뒤(없으면 [설치]·[로그인]) OCR을 실행합니다. 엔진 준비는 사용 안내의 ‘‘외부 OCR 엔진 준비’’를 보세요.'),
        @('07-검토-정리', 7, '검토 · 정리', '원본과 OCR 결과를 나란히 보며 답을 고치고, 놓친 부분은 박스로 다시 읽습니다.'),
        @('08-누적-출력', 8, '누적 · 출력', '학생별 누적 답을 보고, 과제 결과를 XLSX·HWPX로 저장합니다.')
    )
    $html = New-Object System.Text.StringBuilder
    foreach ($s in $steps) {
        $file = Join-Path $out "$($s[0]).mp4"
        $sec = [double](& ffprobe -v error -show_entries format=duration -of csv=p=0 $file)
        $len = '{0}:{1:00}' -f [int][Math]::Floor($sec / 60), [int]($sec % 60)
        [void]$html.AppendLine("  <div class=`"step`"><h3><span class=`"num`">$($s[1])</span>$($s[2])<span class=`"len`">$len</span></h3><p>$($s[3])</p><video controls preload=`"metadata`" src=`"$($s[0]).mp4`"></video></div>")
    }
    $version = (Get-ChildItem (Join-Path $repo 'artifacts') -Directory -Filter 'Songeul-*-win-x64' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).Name.Replace('Songeul-', 'v').Replace('-win-x64', '')
    $tpl = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'index.template.html'), [Text.Encoding]::UTF8)
    $page = $tpl.Replace('{{STEPS}}', $html.ToString().TrimEnd()).Replace('{{VERSION}}', $version)
    [IO.File]::WriteAllText((Join-Path $out 'index.html'), $page, (New-Object Text.UTF8Encoding $false))
    Copy-Item -LiteralPath (Join-Path $repo 'docs\guide\사용 안내.md') -Destination (Join-Path $out '사용 안내.md') -Force
    Write-Output '== index.html'
}
