# SatSim

SatSim 是一款面向 Windows x64 的卫星观测成像工具。可以设置地基或天基观测者、相机、指向与目标轨道，预览星场，生成带 WCS 和曝光时间的 FITS 序列，以及 JPEG、JSON 标注和可选的真值、分割 TIFF。

Unity 负责界面和交互星图。每次曝光会启动独立的 Python 进程，调用 [weigo6/satsim 的 PyTorch 版](https://github.com/weigo6/satsim/tree/pytorch)进行计算。支持 CPU 和 NVIDIA CUDA。

![SatSim 地基星场与曝光预览](Docs/Workbench.png)

[工作台源码](https://github.com/weigo6/SatSim-Workbench) · [星图预览](Docs/Atlas.png) · [标定与天光](Docs/标定与天光.md) · [示例方案](Examples/ground-series-plan.json)

## 开始前

- **使用 Windows 程序**时，解压完整的发布包，在 `SatSim.exe` 所在目录打开 PowerShell。无需安装 Unity。请保留 `SatSim_Data`、运行库和程序的相对位置。
- **从源码运行**时，在项目根目录打开 PowerShell。源码不含可执行文件。按下文配置运行环境后，用 Unity **6000.0.58f2** 打开工程，选择 **Tools → SatSim → Workbench**，或打开 `Assets/SatSimWorkbench/Workbench.unity` 后按 Play。
- 两种方式都需要 **Python 3.11 x64、PyTorch、指定的 SatSim 分支、DE421 和 SSTRC7**。Python 环境、星历和星表需单独准备。以下命令使用 Windows 的 Python 启动器 `py`。如未安装启动器，可用 Python 3.11 的完整路径代替 `py -3.11`。

## 1. 安装 Python 环境

建议使用全新的虚拟环境。旧版和 PyTorch 版都使用包名 `satsim` 和版本号 `0.27.2`，仅按版本号从 PyPI 安装可能得到错误的后端。

```powershell
py -3.11 -m venv .venv
$python = (Resolve-Path .\.venv\Scripts\python.exe).Path
& $python -m pip install --upgrade pip
```

**先选一种 PyTorch 构建**。以下是本项目使用的 2.10.0 版本，普通电脑选 CPU。使用 CUDA 12.8 构建需要兼容的 NVIDIA 显卡与驱动。

```powershell
# CPU
& $python -m pip install torch==2.10.0 --index-url https://download.pytorch.org/whl/cpu

# NVIDIA CUDA 12.8 用户改用下面一行，去掉开头的 # 后执行
# & $python -m pip install torch==2.10.0 --index-url https://download.pytorch.org/whl/cu128
```

**再选一种方式安装 SatSim**。pip 会一起安装 NumPy、Astropy、Skyfield、POPPY、Pillow、tifffile 等依赖，首次安装通常需要联网。

### 方式 A · 本地 wheel

如果已有 PyTorch 版的 `pypi-dist.zip`，将它放在下载目录。压缩包内含 wheel 和源码包，先解压，再将 wheel 交给 pip。

```powershell
Expand-Archive -LiteralPath "$HOME\Downloads\pypi-dist.zip" -DestinationPath .\.venv\dist
$wheel = ".\.venv\dist\satsim-0.27.2-py2.py3-none-any.whl"
Get-FileHash $wheel -Algorithm SHA256
& $python -m pip install $wheel
```

本次验证所用 wheel 的 SHA-256 为 `2027e6d396f2f9589a1defbacb4e577c33a490636a0e82e596eb66e5910d1624`。该文件不随工作台分发。

### 方式 B · 从 GitHub 安装

安装 Git 后运行以下命令。[requirements.txt](requirements.txt) 固定到 PyTorch 分支的 [c86a9c8](https://github.com/weigo6/satsim/commit/c86a9c8f83d5dafa10d6c5ffd3dcdcd5f7399a7f)。

```powershell
& $python -m pip install -r .\requirements.txt
```

### 检查环境

```powershell
& $python -m pip check
& $python -I -c "import torch, satsim; from satsim.util import resolve_device; print(satsim.__version__, torch.__version__, resolve_device('auto'))"
```

正常时应显示 SatSim `0.27.2`、PyTorch 版本和 `cpu` 或 `cuda`。若缺少 `resolve_device`，请检查是否安装了指定分支。程序默认自动选择设备。需要强制使用 CPU 时，在同一个 PowerShell 窗口执行 `$env:SATSIM_DEVICE = 'cpu'`，再启动程序。也可指定 `cuda:0`。指定的 GPU 不可用时会报错。删除该环境变量即可恢复自动选择。

## 2. 配置星历和星表

已有数据可直接在 **路径设置** 中浏览选择，无需复制。按默认布局放置时，相对路径以 `SatSim.exe` 所在目录为准，在 Unity 编辑器中则以项目根目录为准。

| 路径设置 | 默认位置 | 说明 |
| --- | --- | --- |
| Python 解释器 | `.venv/Scripts/python.exe` | 使用上一步安装好依赖的解释器 |
| DE421 行星星历 | `data/skyfield/de421.bsp` | 选择 [JPL DE421](https://ssd.jpl.nasa.gov/ftp/eph/planets/bsp/de421.bsp) 文件，保留原文件名 |
| SSTRC7 星表目录 | `data/sstrc7/` | 直接包含 `sstrc.acc` 和 `s0000.cat` 至 `s1799.cat` 分区文件 |
| 银河全景图 | `data/milkyway.png` | 可选的 J2000 赤道全景图。缺图时仍可显示星点和生成 FITS |
| 输出与缓存 | `Runs/` 和 `Runs/.cache/` | 需要写权限。缓存栏留空时跟随输出目录 |

如需试运行，可参考[引擎的 Windows 说明](https://github.com/weigo6/satsim/blob/pytorch/WINDOWS_PYTORCH.md)，下载[上游精简测试星表](https://github.com/ssc-ai/satsim/releases/download/test-assets-v1/sstrc7-test-catalog.zip)。解压后选中索引所在的目录。测试数据只适合检查流程，科学计算请使用完整且经过核对的星表。首次打开视觉预览需要扫描星表生成亮星缓存。

在 **路径设置 → 检查路径** 中检查文件，修改后点击 **保存路径**。个人设置保存在 `%USERPROFILE%\AppData\LocalLow\SatSim Tools\SatSim\locations.json`。程序更名后旧设置需重新选择。工作台只从所选解释器导入引擎，载入他人的方案不会更改解释器或星表路径。

部署默认值位于 `Assets/StreamingAssets/SatSimWorkbench/paths.json`，发布包内对应 `SatSim_Data/StreamingAssets/SatSimWorkbench/paths.json`。若在源码目录配置环境后使用 `Build/SatSim.exe`，可在路径设置中选择项目根目录下已有的解释器及数据。

## 3. 生成第一帧 FITS

1. 启动 `SatSim.exe`，选择 **地基星场**。预设会替换表单，已有工作请先保存方案。
2. 点击 **校验并导出配置**。程序加载 PyTorch 和 SatSim，检查参数并导出配置。此步骤不产生曝光图。
3. 点击 **生成 FITS**。完成后在右侧查看 JPEG，点击 **打开目录**，找到 `exposure/ImageFiles/exposure.0000.fits`。场景默认是 512 × 512 像素、1 秒曝光。
4. 在 **使用教程** 中搜索要调整的参数。**视觉预览** 支持滚轮缩放、拖动和双击居中。用 **设为赤经赤纬** 会将当前中心写回固定指向并覆盖动态跟踪。

在[银河中心](Docs/Galaxy.png)查看大范围星场，或用[相机取景](Docs/Detail.png)放大到观测视场。视觉预览采用静态 J2000 星表。亮度和光晕滑杆只改变显示。定量测量请读取 FITS 或真值 TIFF。

### 示例和输入

| 用途 | 文件或入口 |
| --- | --- |
| 多帧地基观测 | [地基序列](Examples/ground-series-plan.json) |
| 天基二体跟踪 | [朗伯球目标](Examples/space-lambert-plan.json) |
| 分页导入原生配置 | [完整 JSON](Examples/external.json) 或 [相机](Examples/fpa.json)、[观测者](Examples/site.json)、[跟踪](Examples/track.json)、[目标](Examples/obs.json) |
| 标定与背景 | [五张输入图](Examples/Sensor/maps-plan.json)、[晨昏方案](Examples/Sensor/twilight-plan.json) |

使用 **载入方案** 打开 `*-plan.json`。标定文件的相对路径按方案目录解析，请保留整个 `Examples/Sensor` 目录。各页的 **导入 JSON** 只读取相关静态字段，不执行动态脚本。观测时刻使用 UTC，二体状态使用 km 和 km/s，视场采用 TAN 切平面跨度。请自行核对历元、坐标系、可见性和光度参数。

### 输出与排错

每次提交会创建独立任务目录。**打开目录** 指向最近一次提交，预览仍可保留上次成功曝光。

- `request.json` 是输入快照，`satsim-input.json` 是引擎配置，`inputs.json` 记录标定摘要。带图任务可载入 `replay.json`，使用归档副本复跑。
- `exposure/ImageFiles/` 保存 FITS，`exposure/AnnotatedImages/` 保存 JPEG，`exposure/Annotations/` 保存 JSON 和可选 TIFF。
- 成功曝光会写入 `result.json`，记录实际设备、版本、种子、帧统计和 FITS 校验值。不同设备之间的随机噪声和浮点结果可能不同。
- 失败时查看任务目录的 `error.txt` 和 `engine.log`。取消可能留下部分文件。显存不足时可先减少过采样、关闭分割或改用 CPU。POPPY 要求两个轴的角像素尺度相同。

## 开发与验证

用 Unity 的 **Tools → SatSim → Build Windows** 构建 Windows x64 程序。输出位于 `Build/SatSim.exe`，运行时请保留整个程序目录。分发时只取构建生成的程序、数据目录和运行库，附上 `README.md`、`requirements.txt`、`Docs/` 和 `Examples/`，排除任务、缓存和个人配置。

在源码根目录、已配置依赖的 PowerShell 中运行下列检查。Python 脚本按项目默认布局查找数据，不读取 Unity 个人设置。若数据在别处，可先设置 `SATSIM_SKYFIELD_LOAD_DIR`（包含 `de421.bsp` 的目录）和 `SATSIM_SSTR7_PATH`（星表目录）。

```powershell
.\.venv\Scripts\python.exe -I -B -X utf8 Tests\acceptance.py
.\.venv\Scripts\python.exe -I -B -X utf8 Tests\sensor_sky.py
```

测试结果写入已忽略的 `Verification/`。构建后，运行 `& .\Build\SatSim.exe -satsim-smoke | Out-Null` 可按程序当前路径设置生成一帧并自动退出，退出码 0 表示成功。
