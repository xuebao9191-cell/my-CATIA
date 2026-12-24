@echo off
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ws = New-Object -ComObject WScript.Shell; $desk = [Environment]::GetFolderPath('Desktop'); $lnk = Join-Path $desk 'CatiaAICADCAM.lnk'; $sc = $ws.CreateShortcut($lnk); $sc.TargetPath = '%~dp0CatiaAICADCAM.exe'; $sc.WorkingDirectory = '%~dp0'; if (Test-Path '%~dp0assets\thanos_icon.ico') { $sc.IconLocation = '%~dp0assets\thanos_icon.ico,0' }; $sc.Description = 'CATIA V5R20 离线建模·图片/DXF转3D·加工G代码工作台'; $sc.Save(); Write-Output ('已创建桌面快捷方式: ' + $lnk)"
pause
