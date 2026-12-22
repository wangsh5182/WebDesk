# Web Desktop V2.0

The search bar is pinned to the top center of the Windows desktop workspace. The button on the right shows the name of the current search engine. Enter a keyword and click the button or press Enter to search. When the search box is empty, clicking the button opens the configured home URL of the current engine in your default browser.

## Usage

1. Extract the entire Windows x64 portable ZIP archive to a writable directory, then double-click `WebDesktop.exe` to run it. Keep the executable together with the DLLs in the same folder.
2. On the Windows desktop, press Alt+Up or Alt+Down to cycle through the enabled search engines. Press Alt+H, or right-click the green notification-area icon and choose **Hide Search Bar** (隐藏搜索栏) or **Wake Search Bar** (唤醒搜索栏). Hiding the bar releases the embedded browser and desktop rendering resources. Waking it restores the search mode, engine, and draft text. You can also double-click the tray icon to show the bar. You can type while the page reloads. If a desktop icon overlaps the search bar, the desktop icon takes precedence.
3. Press Alt+G on the desktop or open **Manage Search Engines** from the tray menu. Switch between the regular search and AI search tabs to manage each group. Press Alt+G in the manager to hide it. Select an entry to edit it, enable or disable it, delete it, or set it as the default. A default engine must be replaced before it can be disabled or deleted.
4. Right-click the tray icon and choose **Set Opacity** to adjust the transparency of the web content. The default is 30%. Use **Shortcut Settings** to change or clear any shortcut. When saving, Web Desktop checks for duplicate key combinations and for combinations reserved or already in use by Windows. Click **Cancel** to discard unsaved changes and close the window.
5. Choose **Enable Start with Windows** (开启开机启动) in the tray menu. At your next Windows sign-in, the app starts in the tray and loads the web page when you wake the search bar. After exiting the app, double-click `WebDesktop.exe` to start with the bar visible. Choose **Disable Start with Windows** (关闭开机启动) to turn off automatic startup.

## Web Pages and Search

Web Desktop reports shortcut conflicts on manual launch or the first time you wake the bar after automatic startup. Choosing "No" clears the conflicting shortcut and saves the change. If both engine-switching shortcuts are empty, the search bar falls back to the last selected available engine, or to the default engine if that one is unavailable. To restore engine switching, enter and save a valid key combination in **Shortcut Settings**.

You can use a Chinese input method in the Baidu search box. If suggestions appear after you type, click one, or use the Up and Down arrow keys to select one and press Enter to search.

Baidu and Google are enabled on first launch, with Baidu displayed. The built-in Bing, Sogou, 360, Yahoo, and bilibili engines are disabled by default. On subsequent launches, the last selected engine is restored; if it has since been disabled or deleted, Web Desktop falls back to the default engine.

When adding an engine, enter a button name and a home URL. Web Desktop detects the search box and suggestions provided by that page. While a page is loading, fails to load, or has no usable search box, you can still type into the desktop search bar. If the Baidu box already contains a keyword, click "Baidu" or press Enter to open the search results directly. If the Baidu box is empty, or page-based search is unavailable for another engine, clicking the button or pressing Enter opens the configured home URL. GET-based searches on custom sites can be handed straight to the browser, while searches that rely on POST, a logged-in session, or internal page state may need to be run on the original site.

## AI search

1. On the desktop, use Alt+Shift+Up or Alt+Shift+Down to cycle between regular and AI search. Both shortcuts are configurable. Alt+Up and Alt+Down cycle through enabled engines in the active mode. Web Desktop preserves typed text as you switch and remembers the selected engine in each mode.
2. In AI mode, press Enter or click the engine button. Web Desktop copies your question to the clipboard and opens the site in your default browser. In Chrome or Edge, it uses Windows accessibility to find a suitable empty chat editor and paste the question. You send it from the site. An empty query opens the site and preserves the clipboard.
3. Open the AI search tab in **Manage Search Engines** to manage AI engines. Add a site with a button name and home URL. DeepSeek, Qianwen, Doubao, and ChatGPT are enabled by default, with DeepSeek selected on first use.

Automatic filling is part of the portable app. If the site asks you to sign in, has an existing draft, or its editor cannot be identified, use Ctrl+V in the chat box to paste the question.

## Requirements

Web Desktop runs on 64-bit Windows 10/11 using Windows Explorer as the desktop, and requires .NET Framework 4.8 and the Microsoft Edge WebView2 Runtime. If WebView2 is missing, install the Evergreen Runtime provided by Microsoft: [Microsoft WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download-section).

Configuration and embedded browsing data are stored in the `Data` folder next to the executable. Exit Web Desktop before backing up this folder and reusing it with V2.0. AI site sessions belong to the profile in your default browser.

If you upgrade in the same folder, launch V2.0 manually once to update an existing startup entry. Before moving to another folder or deleting the app, disable startup. You can enable it again from the new location.

## Building from Source

Open PowerShell in the project root and run the following command. The source code and build script are in `src`. The script uses the .NET Framework C# compiler included with Windows; the first build needs to download the WebView2 SDK from NuGet.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1
```

The portable release folder is `release/WebDesktop_win-x64`. The ZIP filename and its top-level folder include the version. For example, extracting `WebDesktop_V2.0_win-x64.zip` creates `WebDesktop_V2.0_win-x64`. Use `-OutputDirectory` to specify the output location for candidate packages. Build caches are in `tmp`.
