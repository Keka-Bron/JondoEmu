param([Parameter(Mandatory=$true)][string]$Models, [Parameter(Mandatory=$true)][string]$FFDec)
$ErrorActionPreference="Stop"
$jar=(Resolve-Path -LiteralPath $FFDec).Path
Push-Location -LiteralPath $Models
try {
$spec=Get-Content cycles.json -Raw | ConvertFrom-Json
foreach($char in $spec){
 $id=$char.id
 foreach ($anim in ($char.cycles.PSObject.Properties |Sort-Object @{Expression={$_.Name -ne "AnimStatique_1"}})){
  $name=$anim.Name
  if ("$id" -notmatch '^[0-9]{4}$' -or $name -notmatch '^Anim(Statique|Marche|Course|Hit|Mort|Attaque[0-9]+)_[15]$'){throw 'Invalid clip'}
  $dest="render/$id/$name"
  if((Test-Path "$dest/1.png") -and (Get-ChildItem "$dest" -Filter '*.png').Count -eq $anim.Value){continue}
  & java '-Djava.awt.headless=true' '-Duser.home=./profile' -XX:ActiveProcessorCount=3 -Xmx512m -jar $jar -ignorebackground -zoom 2 -export frame $dest "cycles/$id/$name.swf" *> render.log
  if($LASTEXITCODE -ne 0 -or (Get-ChildItem -LiteralPath $dest -Filter '*.png').Count -ne $anim.Value){throw "Export $dest"}
 }
 Write-Output "ok $id"
}
} finally { Pop-Location }
