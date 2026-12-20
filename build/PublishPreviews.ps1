$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:GITHUB_REPOSITORY_ID -ne '1504254091' -or
    $env:VOX_TAG -notmatch '^v\d+\.\d+\.\d+$' -or $env:GITHUB_REF -ne 'refs/heads/main') {
  throw 'Only stable releases on main may update the screenshots'
}
$api = 'repos/takiato/VoxStudio/git'
function Submit-VoxGitObject($path, $data, $method='POST') {
  $reply = $data | ConvertTo-Json -Compress -Depth 8 | gh api "$api/$path" -X $method --input -
  if ($LASTEXITCODE -ne 0) { throw "Cannot create $path" }
  $reply | ConvertFrom-Json
}
$base = git rev-parse 'HEAD^{tree}'
if ((git rev-parse HEAD) -ne $env:GITHUB_SHA) { throw 'Wrong commit' }
$files = foreach ($name in 'home','phone','actions','community','system','updates','changes','english','mobile') {
  $png = [IO.File]::ReadAllBytes((Resolve-Path "screens/$name.png"))
  if ($png.Length -lt 12000 -or $png.Length -gt 1500000 -or [BitConverter]::ToString($png,0,8) -ne '89-50-4E-47-0D-0A-1A-0A') { throw 'Invalid image' }
  $blob = Submit-VoxGitObject 'blobs' @{content=[Convert]::ToBase64String($png);encoding='base64'}
  @{path="docs/$env:VOX_TAG/$name.png";mode='100644';type='blob';sha=$blob.sha}
}
$tree = Submit-VoxGitObject 'trees' @{base_tree=$base;tree=$files}
if ($tree.sha -ne $base) {
  $commit = Submit-VoxGitObject 'commits' @{tree=$tree.sha;message="Vox Studio $env:VOX_TAG screenshots";parents=@($env:GITHUB_SHA)}
  Submit-VoxGitObject 'refs/heads/main' @{sha=$commit.sha;force=$false} PATCH | Out-Null
  "VOX_RELEASE_SHA=$($commit.sha)" >> $env:GITHUB_ENV
}
