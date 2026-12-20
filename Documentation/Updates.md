# 构建与增量更新

主项目仓库：<https://github.com/anqtal/AffdataEdit>

独立更新器：<https://github.com/anqtal/AffdataEdit-Updater>

构建 Windows x64 和 macOS（仅 Apple 芯片）。每次 push 到 master 自动构建；本地未 push 的 commit 不会触发。
只通过 R2 发布，不再发布 GitHub Release 或 artifact，安装和更新都通过独立更新器，
只提供最新版本。各平台构建成功后上传 R2，并获取独立更新器的最新 Release，校验 SHA-256
后单独发布到 R2 的 `updater/<平台>/`。构建失败保留上一版。

显示版本使用 UTC 构建日期，格式为 `yyyy.MM.dd`（例如 `2026.11.12`），由 Windows 和 macOS 的构建方法自动填写。更新清单继续使用完整 commit SHA 作为构建身份，同一天的多次发布也能正常检测和更新。

## GitHub 配置

主仓库 Actions Variables：

- `R2_ACCOUNT_ID`：Cloudflare Account ID。
- `R2_BUCKET`：`affdataedit-updates`。
- `R2_PUBLIC_URL`：bucket 公开 HTTPS 根地址，不带 `/windows` 或 `/macos`。

主仓库 Actions Secrets（不要提交凭据到仓库）：

- `R2_ACCESS_KEY_ID`、`R2_SECRET_ACCESS_KEY`：仅此 bucket 的对象读写权限。
- `UNITY_EMAIL`、`UNITY_PASSWORD`。
- `UNITY_LICENSE` 或 `UNITY_SERIAL`：与 GameCI 激活流程兼容的许可证。

Unity 版本自动读取 `ProjectSettings/ProjectVersion.txt`。Windows 和 macOS 目标都使用
Linux runner 交叉构建，需要 GameCI 对应版本的编辑器镜像。
`WindowsCiBuild.Build` 只构建主场景，并拒绝带构建 warning/error 的产物。
Windows 文件选择器先在 Windows runner 用 MSVC 编译 `Native/Windows/FileBrowser.cpp`，
再通过 CI artifact 放入 `Assets/SFB/Plugins/Windows`。它直接调用系统 IFileDialog，
不依赖 Unity 不支持的 Windows Forms。CI 允许这一个生成的未跟踪 DLL 参与构建。

## R2 发布约定

`<前缀>` 为 `windows`、`macos`、`updater/windows`、`updater/macos`：

- `<前缀>/objects/<SHA256>`：不可变文件对象，重复内容跳过上传。
- `<前缀>/releases/<commit>.json`：当前发布版本的完整文件清单。
- `<前缀>/latest.json`：客户端下载的最新清单，最后上传，`Cache-Control: no-store`。

macOS 清单路径以 `AffdataEdit.app/` 开头（`updater-config.json` 和 `build-version.txt`
在其旁边），有执行权限的文件标记 `"executable": true`。Burst 的 `*_DoNotShip`
调试信息不发布。

使用自定义域名时，不要让 CDN Cache Rule 覆盖 latest.json 的 no-store。
目前可使用 bucket 的 r2.dev 公开地址，它有限流，正式分发建议绑定自定义域名。
每个前缀发布成功后，发布器核对最新清单引用的文件，再立即清理该前缀的旧清单和旧版独有文件。
正在下载旧版的用户如遇到文件已删除，重新运行更新器即可获取最新清单。

## 客户端

第一次从 <https://github.com/anqtal/AffdataEdit-Updater/releases> 下载更新器并运行，
它下载完整程序并把自己复制到安装目录：Windows 为更新器所在目录，macOS 为
`/Applications/AffdataEdit/`（未签名，首次需在“系统设置 → 隐私与安全性”中允许）。

普通版与 Windows 便携版均可跳过本次更新。Windows 统一程序更新后继续使用该目录已选的模式和已安装资源。更新器按
文件大小和 SHA-256 只下载新增或修改的文件，应用更新并启动程序。更新器只更新
AffdataEdit；AffdataEdit 在后台更新更新器，双方都不替换正在运行的自己。

Windows 不删除本地额外文件；macOS 整体替换 `AffdataEdit.app`，删除新版已没有的文件。
这是整个文件级的增量更新，大型 Unity 资源文件变化时仍需下载完整文件。

## Windows 分发与旧安装迁移

“设置 → 常规 → 本地模式”控制当前安装目录的账号、云端打开、保存和实时同步。首次启动时，普通安装默认关闭，带 `portable.flag` 的新目录默认开启。安装目录的 `settings.json` 单独记录首次默认值来源 `portableDefaults` 和用户选择 `localMode`。后续启动优先读取这两个值，覆盖解压同一 ZIP 和安装程序更新都保留选择。切换模式时，已打开的云端谱面先将未保存修改写入当前目录的本地谱面副本。保存失败时保持原模式。账号文件、缓存、背景和脚本继续保留。

20261208-optional 两种旧包都没有标记。旧普通版完成设置迁移后有 `migrationVersion: 2`；旧 portable 的设置没有该记录，并包含内容可校验的 `Themes.json` 和 `Diamonds/Diamonds.json`。首次运行统一程序时，用这两个索引的 SHA-256 识别旧 portable。目录名和系统账号登录状态均不参与判断。两个索引被修改、删除，或普通目录混入完整私有素材时，来源可能无法还原。需要便携版首次默认值时，在**首次启动统一程序前**在目标安装目录创建空的 `portable.flag`；保留原有设置文件。已经启动过的目录可直接手动切换本地模式，已有热键、音频、频谱和外观设置继续使用。

专属资源延用旧包的安装路径。基础外观索引为 `Appearance/Presets.json` 与 `Catalogue.json`；编辑器另行读取可选的 `Appearance/Themes.json` 和 `Appearance/Diamonds/Diamonds.json`。公开发布器对这些专属路径直接报错，并在上传第一个对象前中止。公开更新只替换受管理的程序文件；用户的开关与可在界面选择的附加资源始终属于该目录。

已核对的 286 个额外路径中，`base_light`、`base_conflict`、`single_light`、`single_conflict` 四张背景与公开基础图片字节相同。它们使用已有基础对象；公开清单只列基础安装路径。其余专属内容的哈希不会出现在公开对象集中。

本地 ZIP 已可独立使用。要让通过公共源更新的旧安装也获得统一程序，须先在明确获准时把该实现作为新的 master 提交发布，等 Windows 的 R2 清单指向这个 SHA。向用户分发且让「立即更新」也能得到统一程序前，先核对线上 Windows 清单已指向统一提交。当前本地构建使用既有 HEAD 作为构建身份，本地未提交改动不会自行成为线上更新。

## 分级发布

两版共用现有启动窗口和 Windows 普通版清单 `windows/latest.json`。有新版时，两个按钮始终为「立即更新 / 暂不更新」。点「暂不更新」进入当前编辑器；点「立即更新」启动独立更新器，在原目录更新统一程序。

| 有新版时的情况 | 标题 | 原因区域 |
| --- | --- | --- |
| 最新版本是重要更新 | 发现新版本 \| 重要更新 | 显示本次重要更新的说明 |
| 最新版本是普通更新，用户尚未安装最近一次重要更新或其后续版本 | 发现新版本 \| 重要更新 | 显示最近一次重要更新的说明 |
| 其他普通更新 | 发现新版本 | 收起 |

说明按纯文本显示，保留换行。说明缺失、为空或全是空白时，按钮紧跟标题。跳过更新后，下次仍按已安装的版本判断。用户可直接安装最新版，无需逐个安装中间版本。

`build-version.txt` 和清单的 `version` 继续使用完整 commit SHA。SHA 相同直接进入编辑器。安装目录有 SHA 匹配的 `build-release.json` 且远端也带有效序号时，用 `versionSequence` 避免向旧版回退。序号取完整仓库的 `git rev-list --first-parent --count <SHA>`。旧清单或旧安装只有 SHA 时，按 SHA 是否相同判断。

发布器沿当前发布提交的第一父链查找最近一个带 `important-*` 标签的提交。附注标签取完整注释（首行与正文），以 UTF-8 读取，去掉首尾空白和独立签名。轻量标签只标记重要性。若多个标签匹配，按标签名称排序，取第一个非空注释。发布器仍校验第一父链历史、旧清单序号和最新清单的 ETag。

`important` 和 `reason` 只描述当前版本。普通更新如果包含之前的重要更新，发布器另写入最近的重要版本序号 `latestImportantSequence` 和说明 `latestImportantReason`。本地序号低于该序号时显示重要更新。只有 SHA 的安装可用 `versionsSinceImportant` 判断是否已包含该更新，列表覆盖最近一次重要更新到最新版的第一父链，含首尾。缺少历史字段时沿用当前版本的标记。旧客户端仍只读取当前版本的标记，升级后才支持跨版本判断。

新客户端忽略旧清单中的 `minimumSupportedSequence` 和安装目录中的 `update-state/*.floor`、`*.sequence`，无需清理文件。离线检查失败时可点「继续使用」。为兼容先前要求序号与门槛字段成对出现的客户端，新清单把 `minimumSupportedSequence` 固定写为 `0`。旧版程序已经缓存的强制门槛由旧程序自身执行；安装本次新版后即失效。

### 发布命令

以下三组 PowerShell 命令分别用于一次线上发布。先在本地 `master` 提交该次完整改动，确认 `git branch --show-current` 为 `master`、`git show -s --oneline HEAD` 是要发布的提交。通过合并或 squash 产生新提交时，以合并后的 master SHA 为准。仅在用户明确要求发布时执行。工作流监听 master 分支推送，重要标签须在推送该提交前创建，并与分支一次原子推送。单独推送标签不会触发构建。

**小更新**　先确认 `git tag --points-at HEAD --list "important-*"` 输出为空。

```powershell
git push origin master
```

**大更新，不填原因**　使用轻量标签。

```powershell
$tag = "important-$(git rev-parse --short=12 HEAD)"
git tag --no-sign $tag HEAD
if ($LASTEXITCODE -eq 0) { git push --atomic origin master "refs/tags/$tag" }
```

**大更新，填写原因**　替换示例文字。一个 `-m` 参数保留正文中的换行，`--cleanup=verbatim` 保留缩进、空行和以 `#` 开头的正文。

```powershell
$tag = "important-$(git rev-parse --short=12 HEAD)"
$reason = @'
修复部分谱面保存后出现的偏移。
已打开的谱面也可以继续编辑。
'@
git tag -a --cleanup=verbatim -m $reason $tag HEAD
if ($LASTEXITCODE -eq 0) { git push --atomic origin master "refs/tags/$tag" }
```

每次发布使用新的 master 提交。标签名已存在时先核对它指向的 SHA 和注释。若该提交已经推送，补标签后需另行触发对应提交的发布工作流，并核实 master 仍指向该提交；这些都是线上发布操作。

## 本地验证 Windows 启动窗口

先按 [Windows 本地打包](../Tools/BUILD-WINDOWS.md) 准备变量和统一构建。

使用上一节生成的 `$normal` 构建目录和 `$portable` ZIP。脚本自动创建独立的非输入 Windows 桌面；运行期间不切换桌面。测试目录每轮使用新路径，保留日志。

```powershell
$cecil = Get-ChildItem 'E:\AffdataDev\BuildWorkspace\Library\PackageCache\com.unity.nuget.mono-cecil@*\Mono.Cecil.dll' | Select-Object -First 1 -ExpandProperty FullName
$fixtures = Join-Path $run 'fixtures'
python -B -X utf8 Tools/Release/tests/release_fixtures.py $fixtures
python -B -X utf8 Tools/Release/tests/verify_windows_updates.py $normal $fixtures "$run\tier-normal" $cecil
python -B -X utf8 Tools/Release/tests/verify_windows_updates.py $portable $fixtures "$run\tier-portable" $cecil --portable
python -B -X utf8 Tools/Release/tests/verify_distribution.py $normal $portable $cecil "$run\distribution"
$oldNormal = Join-Path $packages 'AffdataEdit-Windows-x64-20261208-optional.zip'
python -B -X utf8 Tools/Release/tests/verify_legacy_distribution.py $normal $oldNormal $baseline $cecil "$run\migration"
Get-FileHash -Algorithm SHA256 -LiteralPath $portable
```

- 分级回归使用临时 Git 仓库的真实标签和内存对象存储，覆盖中文多行、空原因、旧清单、旧门槛缓存和离线启动。重点核对跳过进入编辑器，以及空原因区域高度为零。
- 分发验证分别从普通程序目录和便携解压目录启动，检查首次默认值、模式双向切换和重启，保存云端缓存谱面的未保存修改，并验证本地文件监视与导出入口。
- 实际更新测试从普通构建生成同格式的本机 HTTPS 测试源，配置仅指向回环地址。此项调用系统证书存储。先取得当次授权，再按测试目录 `thumb.txt` 核对独立测试桌面的证书确认，仅信任这张 127.0.0.1 服务器证书。结束时确认移除同一指纹，并核查 `Cert:\CurrentUser\Root` 和测试私钥均已清理。真实 Windows 更新器下载并替换程序集，重启播放器；随后检查相反模式选择及偏好，逐个核验私有文件，并用编辑器的背景按钮、菱形菜单和完整预设按钮实际选用资源。测试清单、请求记录及 `checks.log` 留在本次验证目录。交付最初打包的 ZIP。
- 迁移验证先启动实际的 20261208-optional 两个旧程序生成设置，然后将相同的新普通构建覆盖到两个目录。核对迁移后开关、个性化音量、热键与频谱，并保留旧索引及账号资料。
