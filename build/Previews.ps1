# Run on the isolated Windows release runner only, after tests.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:GITHUB_REPOSITORY_ID -ne '1504254091' -or
    $env:VOX_TAG -notmatch '^v\d+\.\d+\.\d+$') { throw 'Release runner only' }
$dir = (Resolve-Path screens).Path
$html = (Get-Content src/remote.html -Raw -Encoding UTF8).Split('// BOOT')[0].Replace("history.replaceState(null,'','/');",'')
foreach ($font in 'Nunito_600SemiBold.ttf','Nunito_800ExtraBold.ttf') {
  $data = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$dir\assets\$font"))
  $html = $html.Replace("assets/$font","data:font/ttf;base64,$data")
}
$html += @'
const sample={state:{voice:'Робот',activeId:'v3',live:true,muted:false,paused:false,english:false,track:'Импульс'},
 voices:['Оригинал','Бас','Бурундук','Робот','Демон','Призрак','Радиоведущий','Рация','Аноним'].map((name,i)=>({name,art:'v'+i,id:'v'+i})),
 pads:[{id:'s0',name:'Импульс'},{id:'s1',name:'Аркада'}]};
show(sample);
Promise.all([document.fonts.ready,...Array.from(document.images,img=>img.decode())]).then(()=>{
 for(const px of [320,360,390,430,520]){
  document.body.style.width=px+'px';
  for(const tab of ['pads','voices']){
   $(tab).click();
   if(document.body.scrollWidth>document.body.clientWidth+1||grid.scrollWidth>grid.clientWidth+1)throw Error('Overflow at '+px);
  }
 }
 document.body.style.width='';
 if(!document.querySelector('.selected img'))throw Error('No active voice');
 document.title='VOX_PREVIEW_OK';
}).catch(err=>document.title='VOX_PREVIEW_FAILED '+err);
</script></body></html>
'@
$fixture = Join-Path $dir 'demo.html'
$html | Set-Content -LiteralPath $fixture -Encoding utf8NoBOM
$browser = (Get-Command chrome.exe -ErrorAction SilentlyContinue).Source
if (!$browser) { $browser = 'C:\Program Files\Google\Chrome\Application\chrome.exe' }
if (!(Test-Path $browser)) { $browser = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe' }
$info = [Diagnostics.ProcessStartInfo]::new($browser)
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
foreach ($arg in @('--headless','--disable-gpu','--hide-scrollbars','--no-first-run','--disable-background-networking',
  "--user-data-dir=$env:RUNNER_TEMP\vox-browser",'--window-size=520,916','--virtual-time-budget=3500','--dump-dom',"--screenshot=$dir\mobile.png",([Uri]::new($fixture)).AbsoluteUri)) {
  $info.ArgumentList.Add($arg)
}
$child = [Diagnostics.Process]::Start($info)
$dom = $child.StandardOutput.ReadToEndAsync()
if (!$child.WaitForExit(45000) -or $child.ExitCode -ne 0) { throw 'Remote preview failed' }
if ($dom.Result -notmatch '<title>VOX_PREVIEW_OK</title>') {
  $reason = [regex]::Match($dom.Result,'<title>[^<]+</title>').Value
  throw "Mobile layout check failed $reason"
}
foreach ($name in 'home','phone','actions','community','system','updates','changes','english','mobile') {
  $item = Get-Item -LiteralPath "$dir\$name.png"
  if ($item.Length -lt 12000 -or $item.Length -gt 1500000) { throw "Check $name preview" }
}
