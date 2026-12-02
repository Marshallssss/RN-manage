# Release Note Manager · Windows x64
完整解压便携包到普通用户可写的本机目录，双击 ReleaseNoteManager.exe。程序打开浏览器，首次在主机上创建管理员（密码至少 10 位）。托盘图标可再次打开网页或停止服务。默认地址 http://127.0.0.1:3211 。

## 日常使用
1. 在「版本与标签」按真实发布时间顺序建立版本及标签。普通账号可建业务标签；管理员可设置禁止对外标签。
2. 在「全量需求库」录入变更，或在「数据导入」上传 Excel。首张表首行为表头，必填「合入版本」「标题」，另支持「编号」「模块」「内部描述」「对外发布描述」「标签」。原文件与行号保留。预览显示可导入及待处理数量。
3. 在「升级 RN」选起点、终点、客户，组合、筛选、调整顺序和措辞，可保存草稿。核对最终 PDF 后确认归档。在「发布归档」下载 DOCX、XLSX 或 PDF。
4. 在「历史 PDF」导入文本 PDF、查找候选并人工关联。新版根据行首编号或列表标记拆条，可定位原页并保存校订文字。无明确标记的文字保留在原段落；已导入的旧记录保持原样。扫描页 OCR 仍在开发。
5. 迁移旧系统时保留旧库，用一致性副本进行预览。先建立同名版本。当前工具导入有确定来源的需求及其标签，列出归属可疑记录；完整原库作为来源留存。检查待核对记录后再决定是否切换团队入口。

## 存储和备份
业务数据位于 EXE 同目录 data/rn.sqlite。当前阶段原件、正式成品、来源工作簿也保存在库中。可用 RN_DATA 指向独立的本地磁盘目录。正式数据库禁止放入共享文件夹。主机睡眠或退出后服务暂停。
管理员可在「账号管理」立即备份。服务每十分钟检查上次自动备份时间，超过一天时补做，默认保留 7 个自动副本。RN_BACKUPS 可指定批准的异盘或内网备份目录，RN_KEEP_BACKUPS 设置自动保留数量。每次备份通过 SQLite Online Backup 和完整性检查。
恢复前退出托盘并确认目标数据目录；在 Windows PowerShell 中执行：
```powershell
.\ReleaseNoteManager.exe --restore 'E:\RN-backups\选中的备份.sqlite' --confirm
```
等待进程结束再启动。恢复器先校验暂存库，保留被替换数据库为 before-restore-*.sqlite。迁移主机时把发布包及校验过的最终备份带到新机恢复，重新配置证书及备份目录。

## 局域网
先在回环地址初始化管理员。设置 RN_URL 为公司证书覆盖的 HTTPS 地址（含端口），RN_ALLOWED_NETWORKS 为批准的 CIDR 列表，以逗号分隔。通过 Kestrel 的证书配置指定企业证书；推荐使用 Windows 证书存储并给运行账号私钥读取权限。由 IT 放行指定网段和端口。证书、地址或网段变更后重新启动。试点前实测同事电脑的 DNS、证书链和防火墙。
```powershell
$env:RN_URL = 'https://rn-host.example.internal:3211'
$env:RN_ALLOWED_NETWORKS = '192.168.10.0/24'
$env:Kestrel__Certificates__Default__Subject = 'rn-host.example.internal'
$env:Kestrel__Certificates__Default__Store = 'My'
$env:Kestrel__Certificates__Default__Location = 'CurrentUser'
.\ReleaseNoteManager.exe
```

## 开发和验证
在 RN-manage 目录运行 packaging/build.ps1，然后运行 node tests/smoke.mjs。从 web 目录运行 node ui-check.mjs 验证 Edge 两种分辨率。构建需要 .NET 10 SDK 和 Node，便携包运行不需要安装两者或 Office。旧原型和测试位于上级目录。
当前实测覆盖和待办见 CHECKPOINT.md。PDF 由 PdfPig 使用随包 Noto Sans SC 字体生成，Office 文件使用 Open XML SDK。

首次用新版打开 v0.1.0 业务库时，程序在配置的备份目录保存并校验 before-schema-2 备份，再在同一个事务内迁移数据库。迁移失败时事务自动回滚。恢复旧版时退出程序，并用升级前的备份与原版程序配套启动。
