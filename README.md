# RobRun Calculate

Настольный калькулятор для ROB RUN. Включает таймеры ферм и налогов, журнал рулетки и учёт фишек.

Для запуска скачай и открой RobRunDesk.exe.

## Сборка

Из PowerShell в папке репозитория:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /codepage:65001 /win32icon:RobRunDesk.ico /out:RobRunDesk.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll RobRunDesk.cs
```
