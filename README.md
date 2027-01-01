<p align="center"><img src="docs/logo.png" width="96" alt="FrFr Tweak"></p>

# FrFr Tweak

A simple, honest Windows tweak tool for gamers. Every change is explained, backed up first, confirmed by you, and can be undone.

[العربية](#بالعربي)

![Home](docs/screenshots/home-dark-en.png)

## Download

Get `FrFr-Tweak.exe` from the [latest release](../../releases/latest). It is a single file, nothing to install. Windows 10 2004 or newer, or Windows 11, 64-bit.

The app asks for administrator rights because it changes system settings.

### "Windows protected your PC"

The exe is not code-signed, so SmartScreen may warn you the first time. Click **More info** then **Run anyway**. If you would rather check it first:

1. Compare the checksum with `FrFr-Tweak.exe.sha256` from the same release:
   ```powershell
   Get-FileHash .\FrFr-Tweak.exe -Algorithm SHA256
   ```
2. Or build it yourself from this source (see below). The release exe is built by GitHub Actions from this repository, and the build log is public.

## What it does

| Area | What you get |
| --- | --- |
| Home | Live CPU, memory and disk, an optimization score, your PC specs, and a before/after comparison |
| Gaming tweaks | Collapsible sections. Game Mode, Game Bar background recording, hardware GPU scheduling, multimedia and foreground priority, mouse acceleration, Nagle, visual effects, transparency, background Store apps, ads, telemetry level, Start menu web search, a few unneeded services, power plan, USB/PCIe power saving, core parking, hibernation. A separate opt-in section for things you can turn off only if you don't use them (printing, Bluetooth, Xbox services, search indexing, location, taskbar news) |
| Games | Finds Roblox, Steam, Battle.net, Epic, Riot, EA and Ubisoft games. A game profile sets high CPU priority, the strongest GPU and no fullscreen optimizations for that game only. One-click game mode closes only the apps you chose and reopens them after |
| Network | Ping test with jitter and loss to your router and big servers. DNS speed test, with an option to switch to the fastest (undoable) |
| Presets | Light, Balanced, Maximum. You still see and approve every step |
| Cleanup | Temp files, Windows Update downloads, Delivery Optimization, error reports, Recycle Bin, shader caches, Roblox cache, browser caches (never passwords, history or cookies), component store |
| Disk space | Folder sizes, big files in Downloads (move to another drive or delete, only what you tick), big games with launcher-specific move tips, developer and AI caches |
| History | Every run, every change, undo one change or a whole run |
| Settings | Light, dark or system theme. Export and import your setup. Optional update check against GitHub Releases |

## Safety

- **Backup before anything changes.** Each run creates a System Restore point, exports every registry key it will touch to `.reg` files, and writes a `manifest.json` and a log to `Documents\FrFr Tweak\Backups\<date>`.
- **You approve each step.** Before a run you see the full list. Step by step shows what each step does, what you will notice and its risk, then waits for you.
- **Undo.** Registry values, services, power settings and moved files can be restored from History. System Restore is there as a second safety net.
- **Your files.** Nothing in your personal folders is deleted or moved unless you tick that file and confirm.

### Never touched

Windows Defender, Windows Update, SmartScreen, Firewall, UAC, Core Isolation (VBS / Memory Integrity) and CPU security mitigations. Turning these off gives almost no speed and makes the PC much less safe, so FrFr Tweak does not offer them. Startup apps are never changed.

## Screenshots

| | |
| --- | --- |
| ![Tweaks](docs/screenshots/tweaks-light-en.png) | ![Network](docs/screenshots/network-light-en.png) |
| ![Cleanup](docs/screenshots/cleanup-light-en.png) | ![Disk](docs/screenshots/disk-dark-en.png) |
| ![Arabic home](docs/screenshots/home-light-ar.png) | ![Arabic tweaks](docs/screenshots/tweaks-dark-ar.png) |
| ![Run](docs/screenshots/run-dark-en.png) | |

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build -c Release
```

Single-file exe like the release:

```powershell
dotnet publish src/FrFrTweak/FrFrTweak.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

Pushing a tag like `v1.0.1` runs `.github/workflows/release.yml`, which builds the exe, computes the SHA-256 and attaches both to a new release.

## License

MIT

---

<div dir="rtl">

## بالعربي

برنامج بسيط وواضح لتسريع الويندوز للألعاب. كل تغيير ينشرح لك، وتنحفظ له نسخة احتياطية قبل، وأنت توافق عليه، وتقدر تتراجع عنه.

### التحميل

نزّل `FrFr-Tweak.exe` من [آخر إصدار](../../releases/latest). ملف واحد وما يحتاج تثبيت. يشتغل على ويندوز 10 (2004 أو أحدث) أو ويندوز 11، 64-بت.

البرنامج يطلب صلاحيات المدير لأنه يغير إعدادات النظام.

**لو طلع لك "Windows protected your PC":** الملف مو موقّع رقمياً، فممكن SmartScreen ينبهك أول مرة. اضغط **More info** وبعدها **Run anyway**. ولو تبي تتأكد قبل: قارن الـ SHA-256 مع ملف `FrFr-Tweak.exe.sha256` اللي في نفس الإصدار، أو ابنِ البرنامج بنفسك من الكود.

### وش يسوي

- **تويكات الألعاب:** وضع الألعاب، تسجيل Game Bar بالخلفية، جدولة كرت الشاشة، أولوية الألعاب، تسارع الماوس، Nagle، المؤثرات البصرية، الشفافية، تطبيقات الخلفية، الإعلانات، بيانات التشخيص، بحث الإنترنت في قائمة ابدأ، خدمات ما تحتاجها، خطة الطاقة، توفير طاقة USB و PCIe، السبات.
- **إعدادات جاهزة:** خفيف، متوازن، أقصى أداء. وتظل تشوف كل خطوة وتوافق عليها.
- **التنظيف:** الملفات المؤقتة، تنزيلات التحديثات، كاش التوصيل، تقارير الأخطاء، سلة المحذوفات، كاش الشيدرات، كاش روبلوكس، كاش المتصفح (بدون كلمات المرور والسجل والكوكيز).
- **مساحة القرص:** أحجام المجلدات، الملفات الكبيرة في التنزيلات (تنقلها لقرص ثاني أو تحذفها، بس اللي تحدده)، الألعاب الكبيرة مع طريقة نقلها من اللانشر، كاش أدوات البرمجة والذكاء الاصطناعي.
- **الألعاب:** يتعرف على ألعاب روبلوكس وستيم وBattle.net وغيرها، ويسوي لكل لعبة بروفايل (أولوية عالية، أقوى كرت شاشة، بدون Fullscreen Optimizations). ووضع لعب بضغطة يقفل بس البرامج اللي تختارها ويرجعها بعدين.
- **الشبكة:** اختبار بنق مع التذبذب والفقدان، واختبار سرعة الـ DNS مع خيار تحويل للأسرع (وتقدر تتراجع).
- **الرئيسية:** حالة المعالج والذاكرة والقرص مباشرة، ونسبة التحسين، ومقارنة قبل وبعد.
- **السجل:** كل مرة وكل تغيير، وتقدر تتراجع عن تغيير واحد أو عن المرة كاملة.
- **الإعدادات:** فاتح أو داكن، تصدير واستيراد الإعدادات، وفحص التحديثات من GitHub.

### الأمان

- **نسخة احتياطية قبل أي تغيير:** نقطة استعادة للنظام، وتصدير ملفات `.reg` لكل مفتاح بيتغير، و `manifest.json` وسجل في `Documents\FrFr Tweak\Backups`.
- **أنت توافق على كل خطوة:** تشوف وش تسوي، ووش بتلاحظ، ونسبة الخطر.
- **ملفاتك:** ما ينحذف أو ينقل شي من ملفاتك الشخصية إلا لو حددته ووافقت.

**أشياء البرنامج ما يلمسها أبد:** Windows Defender، تحديثات الويندوز، SmartScreen، الجدار الناري، UAC، عزل النواة (VBS)، وحمايات المعالج. وبرامج بدء التشغيل ما يغيرها.

</div>
