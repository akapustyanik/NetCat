#requires -Version 7.2
# Build-time only: no Tor process is started and no running files are replaced.
$ErrorActionPreference='Stop'
$taskRepo=Split-Path $PSScriptRoot -Parent
$taskManifest=Get-Content -Raw -LiteralPath (Join-Path $taskRepo 'src/NetCat.Engine/TrustedTor.json') | ConvertFrom-Json
$taskTarget=Join-Path $taskRepo 'bin/tor'
if(Test-Path -LiteralPath $taskTarget) {
 foreach($taskEntry in $taskManifest.Files.PSObject.Properties) {
  $taskFile=Join-Path $taskTarget $taskEntry.Name
  if(-not (Test-Path -LiteralPath $taskFile) -or (Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash -ne $taskEntry.Value) {throw 'Existing Tor differs from pinned files. Refusing to replace it.'}
 }
 $taskAllowed=@($taskManifest.Files.PSObject.Properties.Name)+@('netcat-source.json','netcat-component.json','netcat-component.sig','tor-official.json')
 foreach($taskFile in Get-ChildItem -LiteralPath $taskTarget -Recurse -File) {
  $taskRelative=[IO.Path]::GetRelativePath($taskTarget,$taskFile.FullName).Replace('\','/')
  if($taskRelative -notin $taskAllowed){throw 'Unexpected file in the existing Tor module.'}
 }
 Write-Output 'Pinned Tor files are already present; no files replaced.'
 return
}
$taskGpg=Join-Path $env:ProgramFiles 'Git/usr/bin/gpg.exe'
if(-not (Test-Path -LiteralPath $taskGpg)){throw 'GnuPG from Git for Windows is required for official signature verification.'}
$taskCache=Join-Path ([IO.Path]::GetTempPath()) ('NetCat-Tor-Verified-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskCache | Out-Null
$taskArchive='tor-expert-bundle-windows-x86_64-'+$taskManifest.BundleVersion+'.tar.gz'
$taskFingerprint='EF6E286DDA85EA2A4BA7DE684E2C6E8793298290'
if($taskManifest.SigningPrimaryFingerprint -ne $taskFingerprint -or $taskManifest.Source -ne ('https://dist.torproject.org/torbrowser/'+$taskManifest.BundleVersion+'/'+$taskArchive)){throw 'Unknown official Tor source.'}
$taskHttp=[Net.Http.HttpClient]::new();$taskHttp.Timeout=[TimeSpan]::FromMinutes(5)
function Save-TorDownload([string]$Url,[string]$File,[long]$Limit) {
 $taskResponse=$taskHttp.GetAsync($Url,[Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
 try {
  $taskResponse.EnsureSuccessStatusCode() | Out-Null
  if($taskResponse.Content.Headers.ContentLength -gt $Limit){throw 'Official Tor download exceeds its size limit.'}
  $taskInput=$taskResponse.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
  $taskOutput=[IO.File]::Open($File,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
  try {$taskBuffer=[byte[]]::new(65536);[long]$taskTotal=0;while(($taskRead=$taskInput.Read($taskBuffer,0,$taskBuffer.Length)) -gt 0){$taskTotal+=$taskRead;if($taskTotal -gt $Limit){throw 'Official Tor download exceeds its size limit.'};$taskOutput.Write($taskBuffer,0,$taskRead)}}finally{$taskOutput.Dispose();$taskInput.Dispose()}
 }finally{$taskResponse.Dispose()}
}
try {
 Save-TorDownload $taskManifest.Source (Join-Path $taskCache $taskArchive) (128MB)
 if((Get-FileHash -LiteralPath (Join-Path $taskCache $taskArchive) -Algorithm SHA256).Hash -ne $taskManifest.ArchiveSha256){throw 'Pinned official Tor archive SHA256 mismatch.'}
 Save-TorDownload ($taskManifest.Source+'.asc') (Join-Path $taskCache ($taskArchive+'.asc')) (64KB)
 # This pinned-fingerprint mirror is documented by Tor's verification guide.
 Save-TorDownload ('https://keys.openpgp.org/vks/v1/by-fingerprint/'+$taskFingerprint) (Join-Path $taskCache 'tor-browser-developers.asc') (1MB)
 & python (Join-Path $taskRepo 'scripts/verification/Import-VerifiedTorBundle.py') --source $taskCache --gpg $taskGpg --git-msys --bundle-version $taskManifest.BundleVersion --tor-version $taskManifest.Version
 if($LASTEXITCODE -ne 0){throw 'Official Tor OpenPGP verification/import failed.'}
}finally{$taskHttp.Dispose()}
