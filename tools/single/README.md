# 将 Windows 引擎和许可文件嵌入桌面程序

先按 [Windows 构建说明](../../docs/windows.md) 生成自包含文件夹。集成步骤会重新编译桌面程序，忽略输入目录顶层的 Luma.exe。构建使用本地 NuGet 运行时包，不联网，不访问照片。

## 复核输入

- 自包含文件夹应仅包含 `luma-engine`、`notices` 和可选的顶层 `Luma.exe`。引擎的 `media` 目录需要包含预览 EXE 和全部经核对的媒体组件。
- 复核源码、引擎、Python 依赖、运行时、媒体组件和许可内容。文件夹版工作目录中的 `components.json` 是本次生成的候选清单。该文件为 UTF-8 JSON 对象，键为正斜杠相对路径，值为小写 SHA-256。通过独立复核取得完整清单和清单文件的 SHA-256，再将两者传给构建器。不要从待打包目录即时生成摘要并自动信任。
- [approved.json](approved.json) 列出必需的组件名称。允许因 Python 修订版本而有所变化的内部模块也必须列入本次复核清单。脚本拒绝重复键、缺件、多余文件、摘要不符和重定向。桌面工程的文件范围由 [desktop.json](desktop.json) 指定，构建过程会检测源码变化。
- 使用自包含构建时的 .NET 10.0.12 包目录。脚本按 [packages.json](packages.json) 核验对应的四个包目录。

## 构建与检查

从仓库根目录执行。将 `$reviewedDigest` 设置为独立复核取得的 64 位十六进制摘要，并替换示例中的清单路径。目标目录须尚不存在。

~~~powershell
$single = @('-3.12','-I','-B','-X','utf8','tools/single/build.py',
    '--payload','.build/standalone','--packages','.build/packages',
    '--approval','.build/reviewed-components.json','--approval-sha256',$reviewedDigest,
    '--output','.build/single-work')
py @single --check
if ($LASTEXITCODE) { throw '预检失败' }
py @single
if ($LASTEXITCODE) { throw '构建失败，保留工作目录供复查' }
Get-FileHash .build/single-work/single/Luma.exe -Algorithm SHA256
~~~

`--check` 只复核输入。默认构建输出 `single` 下全部六个文件，其中五个 .NET 原生库必须和 EXE 一起保留。要生成单 EXE，请为新构建选择另一个空闲目录，并在预检和正式构建前为 `$single` 追加 `'--single-exe'`。使用前确认成功生成 `completed.json`，按其中的摘要核对 `distribution.json`，再按分发清单逐件验证输出。上述步骤不执行 Authenticode 签名。

首次启动时，程序把引擎、预览和许可文件写入当前用户的 `%LOCALAPPDATA%\Luma\Components\0.6.3-<组件摘要前24位>`。进程启动后先复核清单与文件内容，再保持只读句柄。缓存已有损坏时停止，不覆盖旧文件。若对外分发程序，还需一并满足项目和第三方依赖的许可与对应源码要求。
