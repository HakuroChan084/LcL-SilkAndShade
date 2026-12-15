# 丝与影 · Windows 动态壁纸

## 安装与操作

- 运行 SilkAndShadeWallpaper-Setup-x64.exe，选择目录后安装。
- 无需安装 Unity、Wallpaper Engine 或运行本地网页服务器。
- 默认支持桌面直接鼠标交互：在角色区域按住左键拖动可旋转或使用原有织物交互，滚轮缩放，中键拖动平移。Alt+右键拖动环绕视角，普通右键仍弹出 Windows 桌面菜单。
- 从托盘双击图标或按 Ctrl+Alt+W 打开完整控制界面，再按一次返回桌面。托盘的“桌面直接鼠标交互”开关可禁用直接操作。
- 桌面图标、任务栏和其他应用窗口始终优先接收鼠标。若无法可靠取得桌面图标位置，直接操作暂时关闭；完整控制界面不受影响。
- 默认在主显示器以原生分辨率运行，帧率上限 60 FPS。托盘可切换至 45 FPS，两档画质相同。实际帧率取决于分辨率、显卡和其他程序的负载。
- 右键托盘图标可切换显示器、暂停、打开声音或设置登录时启动。默认静音，不会自动设置开机启动。
- 桌面被前台全屏窗口遮挡、锁屏或手动暂停时，壁纸停止绘制。重新露出桌面时会自动恢复，手动暂停需在托盘取消。
- 选择“退出并恢复桌面”即可回到原来的 Windows 壁纸。
- 设置存储于 %LOCALAPPDATA%\LcL\SilkAndShadeWallpaper。卸载时可选择保留。
- 跨屏模式使用一个连续画面。

## 构建

在包含完整场景和已授权角色素材的工程中，用 PowerShell 7 运行 `Tools/Wallpaper/build-wallpaper.ps1`，通过 `-UnityExe` 或环境变量 `UNITY_EDITOR` 指定 Unity 2021.3 的 Unity.exe。需要 Windows Standalone Mono 模块、.NET Framework 4.x 自带的 C# 编译器和 Python 3。脚本在 Build/WallpaperWork 内复用独立的 Windows 构建目录，保留原工程的 WebGL 配置。公开仓库仅包含源码和示例，直接使用壁纸请下载 Release 中的安装程序。

输出至 Build/Wallpaper/。安装包未签名。对外分发前应完成签名并取得第三方资源的分发许可。

## 技术限制

桌面嵌入依赖 Windows Explorer 的 WorkerW/Progman 结构，已包含 Win11 raised desktop 和旧 WorkerW 两条分支。Explorer 更新可能改变该内部结构。遇到无法嵌入时，宿主停止并记录日志，而不是覆盖桌面图标。
全屏/覆盖检测以当前前台窗口覆盖所选显示区域为依据，多个窗口联合作用时可能继续渲染。
鼠标输入通过桌面区域限定的 Win32 鼠标消息与本机共享内存传递，仅捕获角色区域内的有意手势，不保存鼠标轨迹或其他应用输入。
