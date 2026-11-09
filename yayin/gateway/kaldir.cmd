@echo off
rem Yeni gateway servisini durdurur ve kaldirir (Delphi gateway etkilenmez). Yonetici olarak calistirin.
sc stop KarmobilGateway
timeout /t 3 >nul
sc delete KarmobilGateway
netsh advfirewall firewall delete rule name="Karmobil Gateway (yeni)"
echo Kaldirildi. C:\KarmobilGateway klasorunu elle silebilirsiniz.
pause
