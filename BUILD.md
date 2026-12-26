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

构建脚本使用 C# `/unsafe` 选项，在浮窗自己分配的位图和字节数组上做边界检查、4K 岛建画面缩放与逐字节比较。运行时不需要开发工具。

运行 portable 目录中的「物品名浮窗.exe」。Ctrl + Alt + N 暂停或恢复，Ctrl + Alt + H 切换只看指向的物品。平时检测窗口、工具栏和购买对话区域，识别到目标界面后再匹配图标。

如需创建自用的 MaaPetit 集成测试副本，可用 `hosted` 替换 `portable` 参数，并指定另一个输出目录。任务在「实验性任务」中，默认关闭。改动的副本可能提示完整性变化。请保留这些提示，不把测试副本称为官方发行版。

## 回放测试

用三张自己的游戏截图分别作为建设缩略、建设展开、背包输入。`test_scroll.py` 内的 14、56、32 是开发时三张样例的完整格子数量，换样例时要按实际情况调整初始断言。回放固定工具栏并平移物品列表，检查位置和名称是否稳定，也检查移除工具栏后是否仍然显示标签。

```powershell
& ".\portable\python\python.exe" -B -I -X utf8 .\portable\test_scroll.py 缩略.png 展开.png 背包.png
```

用 `test_collection.py` 运行图鉴和花卉规则测试。若同时提供最初五张截图路径，顺序为缩略、展开、背包、花卉、格连，还会核对样例里的数量和购买提示。末尾可选第六张植物展开截图，核对树木、底行花苞及数量。`test_scroll.py` 另可追加 `--plants 植物展开.png`，模拟上一帧标签遮挡图标时的往返滚动。测试脚本使用临时文件。程序的 `--preview 输入.png 输出.png [关键词]` 仅用于离线回放，无权写入日常图鉴。独立版的 ONNX Runtime 许可文件从源码包根目录复制。

源代码和图标数据分别管理。使用者可自行从原项目准备数据，其他游戏图像与品牌的使用范围请向权利方确认。
