# Render.ps1이 쓰는 계산(시험하려고 따로 둠).

function Get-AssTime {
    <# 초를 ASS 자막 시각 h:mm:ss.cc로. 전체 센티초로 한 번만 반올림해 자리 올림이 맞게 한다. #>
    param([Parameter(Mandatory)][double]$Seconds)
    $cs = [long][Math]::Round([Math]::Max([double]0, $Seconds) * 100)
    $h = [Math]::Floor($cs / 360000); $cs -= $h * 360000
    $m = [Math]::Floor($cs / 6000); $cs -= $m * 6000
    $s = [Math]::Floor($cs / 100); $cs -= $s * 100
    '{0}:{1:00}:{2:00}.{3:00}' -f [long]$h, [long]$m, [long]$s, [long]$cs
}

function Get-SpeedCuts {
    <#
    이벤트 로그의 speedup_start/speedup_end를 순서대로 짝지어 (시작, 끝, 배속) 구간 목록을 만든다.
    짝이 안 맞거나 시간이 거꾸로면 녹화가 불완전한 것이므로 멈춘다.
    #>
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Events, [Parameter(Mandatory)][double]$End, [double]$Speed = 8)
    if ($Speed -le 0) { throw "빨리 감기 배속은 0보다 커야 합니다: $Speed" }
    $cuts = New-Object System.Collections.Generic.List[object]
    $t0 = 0.0; $open = $null
    foreach ($e in $Events) {
        switch ($e.kind) {
            'speedup_start' {
                if ($null -ne $open) { throw "빨리 감기 시작이 끝 없이 두 번 나왔습니다($($e.t)초)." }
                if ($e.t -lt $t0) { throw "빨리 감기 시작 시각이 거꾸로입니다($($e.t)초)." }
                $open = [double]$e.t
            }
            'speedup_end' {
                if ($null -eq $open) { throw "빨리 감기 끝이 시작 없이 나왔습니다($($e.t)초)." }
                if ($e.t -le $open) { throw "빨리 감기 끝이 시작보다 앞섭니다($($e.t)초)." }
                $cuts.Add(@($t0, $open, 1.0)); $cuts.Add(@($open, [double]$e.t, $Speed))
                $t0 = [double]$e.t; $open = $null
            }
        }
    }
    if ($null -ne $open) { throw "빨리 감기 끝이 없습니다(${open}초부터). 녹화가 중간에 멈춘 것 같습니다." }
    $cuts.Add(@($t0, ($End + 0.5), 1.0))
    , $cuts.ToArray()
}
