namespace DriveManager.Core;

/// <summary>
/// The cleanup rules DriveManager for Windows ships with. A <c>rules.json</c> file in
/// <c>%LOCALAPPDATA%\DriveManager</c> can add rules or replace these by id, in the same format.
/// </summary>
internal static class BuiltInRules
{
    /// <summary>Rules for the user's own files. They feed the health score and "Clean all Safe items".</summary>
    public const string UserRulesJson = """
[
  {
    "id": "temp-files",
    "title": "Temporary files",
    "detail": "Files apps and installers left in your Temp folder. Anything still in use is skipped.",
    "level": "safe",
    "paths": ["%LOCALAPPDATA%/Temp/*"],
    "minAgeDays": 2,
    "explain": {
      "what": "Scratch files that apps and installers write while they work, in your own Temp folder.",
      "why": "Apps are meant to remove them when they finish, but many never do, so the folder grows for years.",
      "how": "Move them to the Recycle Bin. Only files untouched for two days are suggested, and anything an app still has open is skipped. Nothing you made is kept here."
    }
  },
  {
    "id": "browser-caches",
    "title": "Browser caches",
    "detail": "Copies of web pages and pictures kept by Chrome, Edge, Brave and Firefox. They download again when needed.",
    "level": "safe",
    "paths": [
      "%LOCALAPPDATA%/Google/Chrome/User Data/*/Cache",
      "%LOCALAPPDATA%/Google/Chrome/User Data/*/Code Cache",
      "%LOCALAPPDATA%/Google/Chrome/User Data/*/GPUCache",
      "%LOCALAPPDATA%/Microsoft/Edge/User Data/*/Cache",
      "%LOCALAPPDATA%/Microsoft/Edge/User Data/*/Code Cache",
      "%LOCALAPPDATA%/Microsoft/Edge/User Data/*/GPUCache",
      "%LOCALAPPDATA%/BraveSoftware/Brave-Browser/User Data/*/Cache",
      "%LOCALAPPDATA%/BraveSoftware/Brave-Browser/User Data/*/Code Cache",
      "%LOCALAPPDATA%/Mozilla/Firefox/Profiles/*/cache2"
    ],
    "minSize": 10000000,
    "explain": {
      "what": "Pictures, scripts and pages your browser saved so sites open faster the next time.",
      "why": "Browsers fill their cache up to a limit that is often several gigabytes per profile.",
      "how": "Close the browser, then move them to the Recycle Bin. Your bookmarks, passwords, history and open tabs are not in these folders. Sites load a little slower the first time."
    }
  },
  {
    "id": "app-caches",
    "title": "App caches",
    "detail": "Files apps such as Teams, Slack, Discord and Visual Studio Code keep to start faster. They are rebuilt when needed.",
    "level": "safe",
    "paths": [
      "%APPDATA%/*/Cache",
      "%APPDATA%/*/Code Cache",
      "%APPDATA%/*/GPUCache",
      "%APPDATA%/*/CachedData",
      "%APPDATA%/*/Service Worker/CacheStorage",
      "%LOCALAPPDATA%/*/Cache",
      "%LOCALAPPDATA%/Packages/*/LocalCache",
      "%LOCALAPPDATA%/Packages/*/AC/INetCache"
    ],
    "minSize": 10000000,
    "explain": {
      "what": "Copies of things apps already downloaded or worked out once, such as pictures, chat attachments and previews.",
      "why": "Every app writes its own cache and few of them ever clean up, so caches grow quietly over months.",
      "how": "Quit the app first, then move them to the Recycle Bin. Apps rebuild what they need the next time they run, so a few things may load a bit slower once. They come back over time, which is normal."
    }
  },
  {
    "id": "graphics-caches",
    "title": "Graphics shader caches",
    "detail": "Shaders saved by DirectX and the graphics driver. Games and apps build them again.",
    "level": "safe",
    "paths": [
      "%LOCALAPPDATA%/D3DSCache/*",
      "%LOCALAPPDATA%/NVIDIA/DXCache",
      "%LOCALAPPDATA%/NVIDIA/GLCache",
      "%LOCALAPPDATA%/AMD/DxCache",
      "%LOCALAPPDATA%/AMD/DxcCache",
      "%LOCALAPPDATA%/AMD/GLCache",
      "%LOCALAPPDATA%/Intel/ShaderCache"
    ],
    "minSize": 10000000,
    "explain": {
      "what": "Small graphics programs that games and apps prepared for your graphics card, saved so they don't have to prepare them again.",
      "why": "Each game and each driver update adds new ones, and old ones are rarely removed.",
      "how": "Move them to the Recycle Bin with games closed. The next time you play, the first minutes may stutter a little while they are rebuilt."
    }
  },
  {
    "id": "crash-reports",
    "title": "Crash dumps and error reports",
    "detail": "Memory dumps and reports written when an app crashed. Only useful when tracking down a problem.",
    "level": "safe",
    "paths": [
      "%LOCALAPPDATA%/CrashDumps/*",
      "%LOCALAPPDATA%/Microsoft/Windows/WER/ReportArchive/*",
      "%LOCALAPPDATA%/Microsoft/Windows/WER/ReportQueue/*",
      "%LOCALAPPDATA%/Microsoft/Windows/WER/Temp/*"
    ],
    "minSize": 1000000,
    "explain": {
      "what": "Snapshots of an app's memory taken when it crashed, and the reports Windows prepared to send to Microsoft.",
      "why": "A single crash dump can weigh hundreds of megabytes, and they stay after the problem is gone.",
      "how": "Move them to the Recycle Bin. Nothing stops working. Keep them only if you are tracking down a crash and someone asked you for them."
    }
  },
  {
    "id": "thumbnail-cache",
    "title": "Thumbnail cache",
    "detail": "Previews of pictures and videos that File Explorer keeps. It makes them again.",
    "level": "safe",
    "paths": [
      "%LOCALAPPDATA%/Microsoft/Windows/Explorer/thumbcache_*.db",
      "%LOCALAPPDATA%/Microsoft/Windows/Explorer/iconcache_*.db"
    ],
    "minSize": 1000000,
    "explain": {
      "what": "Small previews of your pictures, videos and documents that File Explorer shows instead of plain icons.",
      "why": "Explorer keeps a preview of every file it ever showed, including files you deleted long ago.",
      "how": "Move them to the Recycle Bin. Explorer may keep some open, which are skipped; restart the PC and try again to clear those. Folders show previews again after a short wait."
    }
  },
  {
    "id": "package-caches",
    "title": "Developer package caches",
    "detail": "Downloaded packages kept by npm, pip, NuGet, Gradle and similar tools. They download again when needed.",
    "level": "safe",
    "paths": [
      "%LOCALAPPDATA%/npm-cache/_cacache",
      "%LOCALAPPDATA%/pip/Cache",
      "%LOCALAPPDATA%/Yarn/Cache",
      "%LOCALAPPDATA%/pnpm-cache",
      "%LOCALAPPDATA%/NuGet/v3-cache",
      "%LOCALAPPDATA%/NuGet/plugins-cache",
      "%LOCALAPPDATA%/go-build",
      "~/.gradle/caches",
      "~/.nuget/packages",
      "~/.cache/*"
    ],
    "minSize": 50000000,
    "explain": {
      "what": "Libraries that npm, pip, NuGet, Gradle and other developer tools downloaded for your projects, kept so they don't download them again.",
      "why": "Every version of every library any project ever asked for stays here, even after the project moved on.",
      "how": "Move them to the Recycle Bin with your editors closed. The next build of each project downloads what it needs again, so it is slower once and needs internet."
    }
  },
  {
    "id": "old-downloads",
    "title": "Old downloads",
    "detail": "Large files in Downloads you have not touched for three months.",
    "level": "review",
    "paths": ["~/Downloads/*"],
    "minSize": 50000000,
    "minAgeDays": 90,
    "explain": {
      "what": "Large files in your Downloads folder that you have not opened or changed for three months.",
      "why": "Downloads keeps everything until you delete it, and most files are used once.",
      "how": "Look through the list and keep what you still want somewhere better, such as Documents. Move the rest to the Recycle Bin."
    }
  },
  {
    "id": "installers",
    "title": "Installers",
    "detail": "Setup programs, disk images and zip files, usually not needed once the app is installed.",
    "level": "review",
    "paths": ["~/Downloads/*.exe", "~/Downloads/*.msi", "~/Downloads/*.msix", "~/Downloads/*.iso", "~/Downloads/*.zip"],
    "minSize": 10000000,
    "explain": {
      "what": "Setup programs (.exe, .msi, .msix), disk images (.iso) and zip files, usually the box an app came in.",
      "why": "Once an app is installed, the installer is left behind in Downloads.",
      "how": "Make sure the app is installed and that you can download it again, then move the installer to the Recycle Bin."
    }
  },
  {
    "id": "old-app-builds",
    "title": "Old app builds",
    "detail": "Earlier Android and iOS builds of your apps. The newest build in each folder is kept. Older ones may be the only copy of a version you released.",
    "level": "review",
    "paths": ["~/**/*.apk", "~/**/*.aab", "~/**/*.ipa"],
    "exceptPaths": ["~/AppData"],
    "minSize": 1000000,
    "keepNewest": true,
    "explain": {
      "what": "Earlier APK, AAB or IPA files of your own apps: the finished app files you install on a phone or send to a store.",
      "why": "Each release script or build drops a new file next to the old ones and nothing removes them.",
      "how": "Keep any version that people still run or that you may need to roll back to. Move the others to the Recycle Bin. The newest file of each type in each folder is never suggested. To stop them piling up, have your release script delete older builds."
    }
  },
  {
    "id": "android-emulators",
    "title": "Android emulators",
    "detail": "Virtual devices of Android Studio, with their system images and data.",
    "level": "careful",
    "paths": ["~/.android/avd/*"],
    "minSize": 100000000,
    "explain": {
      "what": "Pretend Android phones that Android Studio runs on your PC, each with its own system and storage.",
      "why": "Each emulator you create in Android Studio keeps its own disk, which grows as you use it.",
      "how": "Delete the ones you don't need in Android Studio under Device Manager, so its list stays right. Its data and installed apps are lost; the emulator can be created again."
    }
  },
  {
    "id": "device-backups",
    "title": "iPhone and iPad backups",
    "detail": "Local backups made by iTunes or the Apple Devices app. Keep the latest one unless it is also in iCloud.",
    "level": "careful",
    "paths": [
      "%APPDATA%/Apple Computer/MobileSync/Backup/*",
      "~/Apple/MobileSync/Backup/*"
    ],
    "explain": {
      "what": "Full backups of your iPhone or iPad that iTunes or the Apple Devices app made on this PC.",
      "why": "They keep one backup per device, including devices you no longer have.",
      "how": "Keep the backup of a device you still use unless it is also backed up to iCloud. Delete old ones in iTunes (Edit > Preferences > Devices) or the Apple Devices app. A deleted backup cannot be brought back once the Recycle Bin is emptied."
    }
  }
]
""";

    /// <summary>
    /// Rules for files outside the user's folder that belong to Windows or to every user of
    /// the PC. They run only when the user asks to check Windows files, never feed the health
    /// score or "Clean all Safe items", and most of their items need administrator rights to move.
    /// </summary>
    public const string SystemRulesJson = """
[
  {
    "id": "windows-temp",
    "title": "Windows temporary files",
    "detail": "Temporary files of Windows and of programs that run for every user.",
    "level": "safe",
    "paths": ["%SystemRoot%/Temp/*"],
    "minAgeDays": 2,
    "explain": {
      "what": "Scratch files that Windows, installers and background services write while they work.",
      "why": "Services and installers are meant to remove them when they finish, but many never do.",
      "how": "Restart DriveManager as administrator, then move them to the Recycle Bin. Only files untouched for two days are suggested, and anything still in use is skipped."
    }
  },
  {
    "id": "windows-update-downloads",
    "title": "Windows Update downloads",
    "detail": "Update files Windows already downloaded and, usually, installed.",
    "level": "review",
    "paths": ["%SystemRoot%/SoftwareDistribution/Download/*"],
    "minSize": 10000000,
    "explain": {
      "what": "The packages Windows Update downloaded before installing them.",
      "why": "Windows keeps them for a while after installing, and sometimes much longer when an update failed.",
      "how": "Make sure no update is waiting to install or restart (Settings > Windows Update), then move them to the Recycle Bin as administrator. Windows downloads again anything it still needs. Disk Cleanup's \"Windows Update Cleanup\" does the same."
    }
  },
  {
    "id": "windows-logs",
    "title": "Windows logs",
    "detail": "Records kept by Windows setup and system services, useful only to track down a problem.",
    "level": "safe",
    "paths": ["%SystemRoot%/Logs/*", "%ProgramData%/Microsoft/Windows/WER/ReportArchive/*", "%ProgramData%/Microsoft/Windows/WER/ReportQueue/*"],
    "minSize": 1000000,
    "explain": {
      "what": "Log files and error reports written by Windows setup, Windows Update and background services.",
      "why": "They pile up over the life of the PC. Windows trims some of them, not all.",
      "how": "Restart DriveManager as administrator, then move them to the Recycle Bin. Files Windows is writing to are skipped. Keep them if you are tracking down a problem."
    }
  },
  {
    "id": "windows-memory-dumps",
    "title": "System crash dumps",
    "detail": "Memory dumps written when Windows itself crashed (a blue screen).",
    "level": "safe",
    "paths": ["%SystemRoot%/MEMORY.DMP", "%SystemRoot%/Minidump/*", "%SystemRoot%/LiveKernelReports/*"],
    "explain": {
      "what": "A copy of the PC's memory, taken when Windows stopped with a blue screen or a driver hung.",
      "why": "Windows writes one after every such crash so the cause can be found. A full dump can be as large as your memory.",
      "how": "Move them to the Recycle Bin as administrator, unless someone is helping you find the cause of the crashes."
    }
  }
]
""";
}
