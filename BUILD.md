# 从源码构建 Windows 独立版

如果只想使用浮窗，请按 [README](README.md) 下载 Windows 独立版。下面的步骤用于从源码生成运行目录。

构建用的游戏图标包和运行库单独获取。自备 [MaaPetit v0.3.0-beta.4 Windows 便携版](https://github.com/architect9331/MaaPetit/releases/tag/v0.3.0-beta.4) 完整解压目录和 Windows .NET Framework 4.x 的 csc.exe。当前构建脚本按这个版本的运行库文件名和数据格式测试。

在仓库根目录打开 PowerShell。将第一行的示例路径替换为本机 MaaPetit.exe 所在文件夹。第一次构建需要从上游项目获取约 2.5 MB 的家具服饰识别数据。也可以把已验证的同名识别包放在构建脚本旁。构建目标须为新的空目录。若构建脚本旁没有 `plants.npz`，会调用 `prepare_plants.py` 通过星布谷地 BWIKI 获取树木、树苗、灌木图标，缓存于 `.build/plants`。当前版本共 60 个，日常使用无需联网。

```powershell
$mp = 'C:\Apps\MaaPetit'
$pack = 'living-icons-80642a1c.npz'
Invoke-WebRequest -Uri "https://github.com/architect9331/MaaPetit/releases/download/resource-packs/$pack" -OutFile $pack
if ((Get-FileHash -Algorithm SHA256 $pack).Hash -ne '80642a1c91049af6f9d3eb87cda268efe8409f62ab3368b62e772efee4a4c838') { throw '文件校验失败' }
& "$mp\python\python.exe" -B -I -X utf8 build_variants.py portable $mp .\portable
```

独立版构建时还会读取 `seed_icons.json`，生成 80 种种子的本地图集 `seeds.npz`。图标缓存放在 `.build/seeds`。如已有图集，可直接放在构建脚本旁。手动生成时使用含 HTTPS、OpenCV 和 NumPy 的 Python 环境，执行 `python prepare_plants.py .build/seeds seeds.npz --seeds`。

独立版还会从 `crop_icons.json` 生成 `crops.npz`。也可以运行 `python prepare_plants.py .build/crops crops.npz --crops`，或把生成好的文件放在构建脚本旁。作物株和幼苗只在背包常规图标未匹配时检查，首次使用时加载。

构建脚本使用 C# `/unsafe` 选项，在浮窗自己分配的位图和字节数组上做边界检查、4K 岛建画面缩放与逐字节比较。运行时不需要开发工具。

运行 portable 目录中的「物品名浮窗.exe」。Ctrl + Alt + N 暂停或恢复，Ctrl + Alt + H 切换只看指向的物品。平时检测窗口、工具栏和购买对话区域，识别到目标界面后再匹配图标。

如需创建自用的 MaaPetit 集成测试副本，可用 `hosted` 替换 `portable` 参数，并指定另一个输出目录。任务在「实验性任务」中，默认关闭。改动的副本可能提示完整性变化。请保留这些提示，不把测试副本称为官方发行版。

## 回放测试

用三张自己的游戏截图分别作为建设缩略、建设展开、背包输入。`test_scroll.py` 内的 14、56、32 是开发时三张样例的完整格子数量，换样例时要按实际情况调整初始断言。回放固定工具栏并平移物品列表，检查位置和名称是否稳定，也检查移除工具栏后是否仍然显示标签。

```powershell
& ".\portable\python\python.exe" -B -I -X utf8 .\portable\test_scroll.py 缩略.png 展开.png 背包.png
```

用 `test_collection.py` 运行图鉴和花卉规则测试。若同时提供最初五张截图路径，顺序为缩略、展开、背包、花卉、格连，还会核对样例里的数量和购买提示。末尾可选第六张植物展开截图，核对树木、底行花苞及数量。`test_scroll.py` 另可追加 `--plants 植物展开.png`，模拟上一帧标签遮挡图标时的往返滚动。测试脚本使用临时文件。程序的 `--preview 输入.png 输出.png [关键词]` 仅用于离线回放，无权写入日常图鉴。独立版的 ONNX Runtime 许可文件从源码包根目录复制。

运行种子回放时，依次传入开发样例中的「种植及材料」背包截图和「缤纷园艺」商店截图。测试会调用独立版 exe，将离线背包识别结果作为商店输入，核对数量、重复商品、售罄、切页和模拟滚动。未传图时只运行模拟卡片测试。

```powershell
& ".\portable\python\python.exe" -B -I -X utf8 .\portable\test_seeds.py 种子背包.png 缤纷园艺.png
```

运行 `test_buds.py` 可检查图鉴中每种花苞在建设和背包里的判色。可选参数为开发时的 1030 × 282 六格花苞截图，依次是红黄绿向日葵和紫白红帝王花。测试会让它们逐格滚入画面，检查名称和显示颜色是否被之前的格子影响。

### 启动索引

独立版构建时用随包解释器执行 `recognizer.py --prepare-index`，把家具、服饰和食物的原始缩放结果写入 `icon-index-v1.npz`。识别时校对三个图标源，索引缺失、失效或读取失败会回退到原有计算。每个图标保留原有的 212 个四通道采样点。索引不含屏幕坐标、分辨率或玩家物品数量，窗口缩放、格子定位和按背景颜色计算匹配分数仍在运行时完成。树木、花苞和种子仍使用各自的识别库。

更新图标源后重新构建独立版。家具服饰包有单独的文件名和校验值要求，换包时需同步更新。调整缩放算法或采样区域时应更新索引版本。

在源码目录运行 `& ".\portable\python\python.exe" -B -I -X utf8 .\test_startup.py .\portable`，逐项核对名称、类别和像素。

### 多比例离线回放

在源码目录编译以下测试。给测试程序传入独立版目录和本地的基准画面，建议覆盖建设缩略、展开、植物、普通背包、种子背包和格连购买界面。测试会在内存中模拟不同布局，走实际的截取、识别、绘制和再次截取流程，核对名称、花色、坐标与悬停范围。测试使用独立的虚拟库存，未写入个人图鉴。模拟结果不能覆盖游戏在所有设备上的真实布局。

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /unsafe /define:PORTABLE /main:LayoutTests /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$env:TEMP\PetitLabels-layout.exe" Labels.cs Breeding.cs test_layouts.cs
& "$env:TEMP\PetitLabels-layout.exe" (Resolve-Path .\portable).Path .\compact.png .\expanded.png .\bag.png
```

### 16∶10 背包回归

普通的比例模拟不能覆盖游戏增加一排物品的布局。以下回归使用「种植及材料」的九行参考画面，第一个格子为 22 粒小麦种子，末格为 2 株丰硕茄子。测试检查不同大小下的物品名、数量、标签回读和鼠标位置。全屏尺寸回放也会验证顶端、侧栏和底部各自对齐的情况。参考画面只供本地测试，未收录在仓库中。

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /unsafe /define:PORTABLE /main:TallBagTests /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$env:TEMP\PetitLabels-tall.exe" Labels.cs Breeding.cs test_tall_bag.cs
& "$env:TEMP\PetitLabels-tall.exe" (Resolve-Path .\portable).Path .\bag-16x10.png
```

### 花卉杂交助手回归

在源码目录使用独立版解释器。以下命令会离屏检查来源过滤、滚动边缘、耗尽补位、待确认与恢复、配对计数、按钮范围和颜色表。可给两个测试的运行命令分别追加三个本地样例路径。Python 测试依次为花卉缩略、植物展开、种子背包，C# 测试依次为种子背包、花卉缩略、植物展开。样例计数以开发截图为准。

```powershell
& ".\portable\python\python.exe" -B -I -X utf8 .\test_flower_scan.py
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /unsafe /define:PORTABLE /main:BreedingTests /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$env:TEMP\PetitLabels-pairs.exe" Labels.cs Breeding.cs test_breeding.cs
& "$env:TEMP\PetitLabels-pairs.exe" (Resolve-Path .\portable).Path
```

### 托盘自检回归

在源码目录运行以下 PowerShell 命令。测试用模拟窗口状态检查提示、错误优先级和可复制的诊断摘要，并在 100% 到 300% 的七档缩放下离屏绘制启动通知，无需启动游戏。可在测试程序后追加 PNG 输出路径，检查自检窗口的示例布局。

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /unsafe /define:PORTABLE /main:DiagnosticsTests /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$env:TEMP\PetitLabels-check.exe" Labels.cs Breeding.cs test_diagnostics.cs
& "$env:TEMP\PetitLabels-check.exe"
```

源代码和图标数据分别管理。使用者可自行从原项目准备数据，其他游戏图像与品牌的使用范围请向权利方确认。
