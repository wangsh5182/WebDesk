# Web Desktop

The search bar is pinned to the top center of the Windows desktop workspace. The button on the right shows the name of the current search engine. Enter a keyword and click the button or press Enter to search. When the search box is empty, clicking the button opens the configured home URL of the current engine in your default browser.

## Usage

1. Extract the entire Windows x64 portable ZIP archive to a writable directory, then double-click `WebDesktop.exe` to run it. Keep the executable together with the DLLs in the same folder.
2. On the Windows desktop, press Alt+Up or Alt+Down to cycle through the enabled search engines, or Alt+H to hide or show the search bar. Double-click the green icon in the taskbar notification area to show the search bar; double-clicking it again leaves the bar visible. Click the search box to start typing. If the icon and the search bar overlap, the icon takes precedence.
3. Press Alt+G on the desktop to open or hide **Manage Search Engines**; the same shortcut also hides the window from within it. You can also right-click the green icon in the taskbar notification area (it may be tucked behind the up-arrow) to open the manager. Select an entry to edit it, enable or disable it, delete it, or set it as the default. A default engine must be replaced before it can be disabled or deleted.
4. Right-click the tray icon and choose **Set Opacity** to adjust the transparency of the web content; the default is 30%. Use **Shortcut Settings** to change or clear any shortcut. When saving, Web Desktop checks for duplicate key combinations and for combinations reserved or already in use by Windows.
5. The tray context menu shows **Enable Start with Windows** or **Disable Start with Windows**, depending on the current setting. If you plan to move or delete the program, disable startup first.

## Web Pages and Search

Any shortcut conflicts detected at startup are reported on launch. Choosing "No" clears the conflicting shortcut and saves the change. If both engine-switching shortcuts are empty, the search bar falls back to the last selected available engine, or to the default engine if that one is unavailable. To restore engine switching, enter and save a valid key combination in **Shortcut Settings**.

You can use a Chinese input method in the Baidu search box. If suggestions appear after you type, click one, or use the Up and Down arrow keys to select one and press Enter to search.

Baidu and Google are enabled on first launch, with Baidu displayed. The built-in Bing, Sogou, 360, Yahoo, and bilibili engines are disabled by default. On subsequent launches, the last selected engine is restored; if it has since been disabled or deleted, Web Desktop falls back to the default engine.

When adding an engine, enter a button name and a home URL. Web Desktop detects the search box and suggestions provided by that page. While a page is loading, fails to load, or has no usable search box, you can still type into the desktop search bar. If the Baidu box already contains a keyword, click "Baidu" or press Enter to open the search results directly. If the Baidu box is empty, or page-based search is unavailable for another engine, clicking the button or pressing Enter opens the configured home URL. GET-based searches on custom sites can be handed straight to the browser, while searches that rely on POST, a logged-in session, or internal page state may need to be run on the original site.

## Requirements

Web Desktop runs on 64-bit Windows 10/11 using Windows Explorer as the desktop, and requires .NET Framework 4.8 and the Microsoft Edge WebView2 Runtime. If WebView2 is missing, install the Evergreen Runtime provided by Microsoft: [Microsoft WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download-section).

Configuration and browsing data are stored in the `Data` folder next to the executable, so you can take it along when moving the program. When upgrading from an older version, the current opacity setting is preserved and the search engine list is initialized according to the first-launch rules.

## Building from Source

Open PowerShell in the project root and run the following command. The source code and build script are in `src`. The script uses the .NET Framework C# compiler included with Windows; the first build needs to download the WebView2 SDK from NuGet.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1
```

The portable ZIP archive and its extracted directory are in `release`, with names that include the version number. Use `-OutputDirectory` to specify the output folder for candidate packages. Previous releases are in `history`, and build caches are in `tmp`.
