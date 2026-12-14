# 将织物交互接到自己的角色

本工程可以在空场景里预览破口、生成织纹。要让角色也能响应拖动，需要先匹配骨架、网格坐标和场景节点。本页列出代码中实际读取的位置，便于替换为你有权使用的模型。

## 只展示模型和待机动画

在主场景的 `ActorStage` 下新建一个独立的空物体，与 `keQing2` 同级。将它放在角色脚底位置，使用唯一的节点名作为 ID，避开已有角色 ID 和路径分隔符。挂上 [ShowcaseActor](../Assets/Scripts/Tools/ShowcaseActor.cs)，把有权使用的模型放在子节点下，保持根节点初始禁用。

将 `height` 设为模型在世界空间中的身高，镜头按这个值取景。可选填显示名、头像和子节点上带动画控制器的 `idleAnimator`。没有动画控制器时不显示暂停按钮。显示名所需字符应包含在界面字体中。

运行时，角色列表会自动添加该节点。此模式只提供观察、光照、环境、截图和可用的待机控制。不要挂载 `StarRailWardrobeActor`，也无需烘焙织物数据。使用 `-executeMethod AtelierViewerSmoke.RunShowcase` 可在编辑器中用临时几何体检查菜单隔离和角色切换，测试不会保存场景。

## 先分别检查形状和材质

从 **Tools → Silk and Shade → Fabric Preview** 打开独立预览。这个窗口用 [TearProfile](../Assets/Scripts/Stockings/TearProfile.cs) 生成破口的上、下端点及每一行的左右边界，与运行时共用轮廓算法。它显示的是已经撕开后的形状，力度调到 0 仍有最小开口。演示中是否触发撕裂由交互逻辑另外判断。

预览对比中，力度为 0.72，拉力方向为 25°，只改变随机种子。网格间隔为 10 mm。

| Seed 42 | Seed 43 |
| :---: | :---: |
| <img src="Fabric-42.png" width="290" alt="种子 42 的织物破口，上端向右偏移"> | <img src="Fabric-43.png" width="290" alt="种子 43 的织物破口，右侧开口较宽"> |

通过 **Tools → Stockings → Create wardrobe presets** 生成 17 款预设，其中 6 款为过膝款。[预设定义](../Assets/Scripts/Stockings/HosieryCollection.cs)中列出了各项参数。在 Project 窗口中打开 `Assets/Resources/Stockings/Wardrobe.asset`，可查看染色、光泽、粗糙度、弹性和破口大小。要长期保留自定义样式，请同时调整 [WardrobeBake.cs](../Assets/Editor/WardrobeBake.cs) 中的生成逻辑，或在重新生成前备份自己的预设。未提供的 `Look0.png` 到 `Look16.png` 只影响角色缩略图。

## 接入网格和输入

1. **建立角色映射。** [CameraController](../Assets/Scripts/Tools/CameraController.cs) 从 `rotateObject` 下寻找 `keQing2`。替换为你的角色节点，并核对 [StockingSurface](../Assets/Scripts/Stockings/StockingSurface.cs) 读取的 `body`、`hair`、`face`、`Lining` 子节点。手臂、腿部和飘带还使用了具体骨骼名。若只研究破口生成，可以跳过整套角色接入。
2. **校准坐标。** [StockingBake](../Assets/Editor/StockingBake.cs) 中的 `Rig` 路径、`LegCoordinates` 的高度阈值、[StockingDamage](../Assets/Scripts/Stockings/StockingDamage.cs) 的 `Radial` 和 [GarmentBake](../Assets/Editor/GarmentBake.cs) 中的区域划分均按样例网格编写。先按自己的绑定姿态、模型单位和局部轴调整，再生成交互数据。只改文件名无法完成适配。
3. **烘焙表面。** 先在模型副本上操作。烘焙会写入预制体和网格。原入口要求 `Assets/AssetsRaw/KeQin/Idle/body.asset` 和同目录的 `Keqing.prefab`，缺失时菜单禁用。适配后运行 **Tools → Stockings → Bake interaction data**。身体网格的第 3 套 UV（通道索引 2）保存绑定坐标，`Surface.bytes` 保存与顶点顺序关联的 SRF3 数据。网格细分、拓扑或绑定发生变化时重新烘焙。
4. **对齐 CPU 和 GPU。** [HosieryCollection.cs](../Assets/Scripts/Stockings/HosieryCollection.cs) 的 `MaterialHeight` 与 `WornHeight` 在材料坐标和穿着坐标之间转换。连同 `HemRelief` 一起修改时，请同步 [Stocking.hlsl](../Assets/Shaders/Libs/Stocking.hlsl) 的对应公式。先测试静止，再下拉边缘并松开，最后检查破口是否沿着同一片织物移动。
5. **接入界面。** 角色演示的 [WardrobePanel](../Assets/Scripts/Stockings/WardrobePanel.cs) 需要 `Canvas/Panel`、字体、图标和手势素材。可将其替换为自己的 UI。独立预览窗口只使用 Unity 编辑器的内置控件。

## 渲染和构建差异

- 公开版通过 Package Manager 使用标准 URP 12.1.6。在自己的场景中创建并指定 URP 管线和 Renderer，按需要添加 [角色 Renderer Feature](../Assets/Scripts/Render/miHoYoFeature.cs)。若使用旧版光照面板，请为 `UIEvents.outlineRenderer` 赋值，并确保目标 Feature 名为 `Outline`。
- [CharacterLight](../Assets/Scripts/Render/CharacterLight.cs) 使用标准 Bloom，将曝光系数折算到强度中。在线演示使用定制的后处理，画面可能有所差异。使用标准 URP 时请保持默认设置，只有同时提供独立 Bloom 曝光参数和渲染器列表的定制管线才需要定义 `LCL_CUSTOM_URP`。
- [WebGL 桥接](../Assets/Plugins/LcLLoading.jslib) 与 [加载代码](../Tools/pages-runtime.js) 可供集成参考。完整站点模板和部署配置未打包。网页构建入口依赖自己的 `Assets/Scenes/Main.unity`，复用时请同步修改场景路径。
- `Tools/ambience/` 为可选离线音频脚本，部分需要自备录音。Python 工具不会在 Unity 导入时运行。

## 从哪里读代码

| 想了解的效果 | 入口 |
| --- | --- |
| 身体与面部的分区光照、边缘光和描边 | [ToonBody.shader](../Assets/Shaders/ToonBody.shader) · [ToonFace.shader](../Assets/Shaders/ToonFace.shader) |
| 拖动边缘时，如何让纹理和破口随布料滑动 | [StockingHemDrag.cs](../Assets/Scripts/Stockings/StockingHemDrag.cs) · [HosieryCollection.cs](../Assets/Scripts/Stockings/HosieryCollection.cs) · [Stocking.hlsl](../Assets/Shaders/Libs/Stocking.hlsl) |
| 如何根据力度和方向生成破口，让断纱贴合边界 | [TearProfile.cs](../Assets/Scripts/Stockings/TearProfile.cs) · [StockingDamage.cs](../Assets/Scripts/Stockings/StockingDamage.cs) · [TornYarn.cs](../Assets/Scripts/Stockings/TornYarn.cs) |
| 局部网格如何拾取、拉伸和恢复 | [StockingSurface.cs](../Assets/Scripts/Stockings/StockingSurface.cs) · [StockingPatch.cs](../Assets/Scripts/Stockings/StockingPatch.cs) |
| 飘带与裙摆如何跟随骨骼运动 | [RibbonSimulation.cs](../Assets/Scripts/Stockings/RibbonSimulation.cs) · [SkirtSimulation.cs](../Assets/Scripts/Stockings/SkirtSimulation.cs) |
| 如何生成织纹、预设和交互数据 | [WardrobeBake.cs](../Assets/Editor/WardrobeBake.cs) · [StockingBake.cs](../Assets/Editor/StockingBake.cs) |

[返回项目首页](../README.md)
