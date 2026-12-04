$adb="C:\LDPlayer\LDPlayer9\adb.exe"
$pkg="com.com2usholdings.starsailors.android.google.global.normal"
$log="E:\gameqifei\tools\tabledata_watch.log"
"started $(Get-Date -Format s)" | Out-File $log
for($i=0;$i -lt 120;$i++){
  $ext="/storage/emulated/0/Android/data/$pkg/files"
  $sz=(& $adb shell "du -sh $ext 2>/dev/null")
  $td=(& $adb shell "find /data /sdcard -iname 'version.json' -o -iname '*tabledata*' 2>/dev/null")
  $line = "[{0}] ext={1} td=[{2}]" -f (Get-Date -Format HH:mm:ss), ($sz -replace '\s+/storage.*',''), ($td -join ' ')
  $line | Out-File $log -Append
  if($td){ "FOUND $(Get-Date -Format s)" | Out-File $log -Append; break }
  Start-Sleep -Seconds 15
}
"done $(Get-Date -Format s)" | Out-File $log -Append
