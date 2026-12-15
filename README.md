# LcL-SilkAndShade · 丝与影

用 Unity URP 实现风格化角色渲染与实时织物交互。在线试玩可切换刻晴、八重神子、黄泉和镜流。拖动八重神子的发梢、衣摆或耳坠，松手观察回弹。拖动袜口，花纹和破口会随布料一起滑动、堆叠。拉伸面料时，力度和方向会改变破口的形状。

**[在线试玩 · 丝与影](https://csdjk.github.io/LcLGenshinImpact/viewer/)**　·　[下载录屏（25.8 秒，8.36 MB）](https://raw.githubusercontent.com/csdjk/LcL-SilkAndShade/main/Docs/Demo/demo.mp4)　·　[接入指南](Docs/Integration.md)

**[下载 Windows 交互壁纸（x64）](https://github.com/csdjk/LcL-SilkAndShade/releases/latest)**　·　[操作说明](Tools/Wallpaper/README.md)

安装后可在桌面拖动角色、滚轮缩放。双击托盘图标或按 `Ctrl + Alt + W` 切换角色和调整画面。退出程序即可恢复原桌面。

https://github.com/user-attachments/assets/b28c2343-26a4-40f8-928a-6ecaea6086d0

<p>
  <img src="Docs/Demo/overview.jpg" width="49%" alt="角色全身与衣橱界面">
  <img src="Docs/Demo/presets.jpg" width="49%" alt="在 17 款预设中切换到网纹材质">
  <img src="Docs/Demo/stretch.jpg" width="49%" alt="局部拉伸与不规则破口">
  <img src="Docs/Demo/fold.jpg" width="49%" alt="下拉双条纹袜口时的布料堆叠">
</p>

## 在 Unity 中预览

用 **Unity 2021.3.0f1** 打开仓库根目录，选择 **Tools → Silk and Shade → Fabric Preview**。调节力度和角度，点击 **Next** 对比不同的破口。无需角色模型或场景。

[渲染着色器](Assets/Shaders) · [织物与飘带模拟](Assets/Scripts/Stockings) · [编辑器工具](Assets/Editor)

原创代码和文档采用 [MIT 许可](LICENSE)。演示中的角色、美术和音频归各自权利人所有，仓库不含角色模型和完整场景。详见[来源与许可](THIRD_PARTY_NOTICES.md)。
