param(
    [Parameter(Mandatory)][string]$UpstreamCheckout,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$pin = '30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef'
$resolvedOutput = [IO.Path]::GetFullPath($OutputDirectory)
$repository = (& git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the Mizon working tree.' }
if ($resolvedOutput.StartsWith([IO.Path]::GetFullPath($repository).TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $resolvedOutput -eq [IO.Path]::GetFullPath($repository)) { throw 'Choose an output directory outside the Mizon repository.' }
if (Test-Path -LiteralPath $resolvedOutput) {
    if (Get-ChildItem -LiteralPath $resolvedOutput -Force) { throw 'The private source directory must be empty.' }
} else { [IO.Directory]::CreateDirectory($resolvedOutput) | Out-Null }
$sourceNames = 'WinUsb','RadioLink','Protocol','HciProxy','HciProxy.Avdtp','HciProxy.Voice','HandsFreeAg','Rfcomm','UsbIp'
$utf8 = [Text.UTF8Encoding]::new($false)
function Get-PinnedFile([string]$path) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = 'git'
    $start.WorkingDirectory = (Resolve-Path -LiteralPath $UpstreamCheckout).Path
    $start.Arguments = "show ${pin}:$path"
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.StandardOutputEncoding = $utf8
    $p = [Diagnostics.Process]::Start($start)
    try {
        $data = $p.StandardOutput.ReadToEnd().Replace("`r`n","`n")
        $p.WaitForExit()
        if ($p.ExitCode -ne 0) { throw "Cannot read pinned upstream object $path." }
        return $data
    } finally { $p.Dispose() }
}
function Set-Body([string]$text, [string]$method, [string]$body) {
    # Source is pinned. Match the method at its four-space indentation.
    $pattern = '(?ms)^(    (?:private|public|internal) [^\n]*? ' +
        [regex]::Escape($method) + '\([^\n]*?\)\n    \{).*?^    \}'
    $found = [regex]::Matches($text, $pattern)
    if ($found.Count -ne 1) { throw "Unexpected source layout in $method." }
    return [regex]::Replace($text,$pattern,{ param($m) $m.Groups[1].Value + "`n" + $body + "`n    }" })
}
foreach ($name in $sourceNames) {
    $source = Get-PinnedFile "src/WPods.Service/$name.cs"
    if ($name -eq 'UsbIp') {
        # Include the static wire-format codec only. No upstream listener, CLI or OS task registration.
        $split = $source.IndexOf("`n/// <summary>`n/// USB/IP server on", [StringComparison]::Ordinal)
        if ($split -lt 0) { throw 'USB/IP source layout changed.' }
        $source = $source.Substring(0,$split)
    } elseif ($name -eq 'HciProxy') {
        # Windows keeps media, microphones, QoS and calling profiles. Only subscribe to the paired AAP channel.
        foreach ($method in 'RewriteCommand','StopMicLocked','PrepareDeclineLocked','SetCallAudioLocked','LogEvent') {
            $source = Set-Body $source $method ''
        }
        $source = Set-Body $source 'OnCommand' '        return false;'
        $source = Set-Body $source 'CallAudioHeld' '        return false;'
        $decide = $source.IndexOf('private void DecideAclLocked()', [StringComparison]::Ordinal)
        $end = $source.IndexOf('private void FinishAclLocked()', $decide, [StringComparison]::Ordinal)
        $part = $source.Substring($decide,$end-$decide)
        $gated = $part.Replace('if (_links.TryGetValue(handle, out Link? link))',
            'if (_links.TryGetValue(handle, out Link? link) && link.Address == _selectedAddress && !link.Le)')
        if ($part -eq $gated) { throw 'Missing inbound headset scope.' }
        $source = $source.Substring(0,$decide) + $gated + $source.Substring($end)
        $source = $source.Replace('        AapChannel ch;', "        if (address != _selectedAddress) return (Protocol.ErrorNotConnected, null);`n        AapChannel ch;")
    } elseif ($name -eq 'HciProxy.Avdtp') {
        $source = Set-Body $source 'FilterWindowsAcl' '        return false;'
        $source = Set-Body $source 'RestartA2dpAfterMicLocked' ''
        $source = Set-Body $source 'NoteInboundSignalingLocked' ''
    } elseif ($name -eq 'RadioLink') {
        foreach ($method in 'FeedSilence','OnCallAudioStarted','OnCallAudioEnded','OnVoiceLinkChanged') {
            $source = Set-Body $source $method ''
        }
    }
    # Retain this upstream project's implicit imports only in its own compilation units.
    $imports = foreach ($ns in 'System','System.Collections.Generic','System.IO','System.Linq','System.Threading','System.Threading.Tasks') {
        if (!$source.Contains("using $ns;")) { "using $ns;" }
    }
    $content = "// Private build from WPods $pin, GPL-3.0. See UPSTREAM-LICENSE.txt.`n" +
        ($imports -join "`n") + "`n" + $source
    [IO.File]::WriteAllText((Join-Path $resolvedOutput "$name.cs"), $content, $utf8)
}
[IO.File]::WriteAllText((Join-Path $resolvedOutput 'UPSTREAM-LICENSE.txt'), (Get-PinnedFile 'LICENSE'), $utf8)
