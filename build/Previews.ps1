# Run on the isolated Windows release runner only, after tests.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:GITHUB_REPOSITORY_ID -ne '1504254091' -or
    $env:VOX_TAG -notmatch '^v\d+\.\d+\.\d+$') { throw 'Release runner only' }
$dir = (Resolve-Path screens).Path
$html = (Get-Content src/remote.html -Raw -Encoding UTF8).Split('// BOOT')[0].Replace("history.replaceState(null,'','/');",'')
$html += @"
show({state:{voice:'Робот',live:true,muted:false,paused:false,english:false,track:'Импульс'},
 voices:['Оригинал','Бас','Бурундук','Робот','Демон','Призрак'].map(name=>({name})),pads:[]});
</script></html>
"@
$fixture = Join-Path $env:RUNNER_TEMP 'demo.html'
$html | Set-Content -LiteralPath $fixture -Encoding utf8NoBOM
$browser = (Get-Command chrome.exe -ErrorAction SilentlyContinue).Source
if (!$browser) { $browser = 'C:\Program Files\Google\Chrome\Application\chrome.exe' }
if (!(Test-Path $browser)) { $browser = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' }
$info = [Diagnostics.ProcessStartInfo]::new($browser)
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
foreach ($arg in @('--headless','--disable-gpu','--hide-scrollbars','--no-first-run','--disable-background-networking',
  "--user-data-dir=$env:RUNNER_TEMP\vox-browser",'--window-size=520,870',"--screenshot=$dir\mobile.png",([Uri]::new($fixture)).AbsoluteUri)) {
  $info.ArgumentList.Add($arg)
}
$child = [Diagnostics.Process]::Start($info)
if (!$child.WaitForExit(45000) -or $child.ExitCode -ne 0) { throw 'Remote preview failed' }
foreach ($name in 'home','phone','actions','community','system','updates','changes','english','mobile') {
  $item = Get-Item -LiteralPath "$dir\$name.png"
  if ($item.Length -lt 12000 -or $item.Length -gt 1500000) { throw "Check $name preview" }
}
