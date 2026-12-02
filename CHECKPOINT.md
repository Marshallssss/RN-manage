# RN Manager 开发交接
可运行包位于 artifacts/ReleaseNoteManager，双击 ReleaseNoteManager.exe。旧原型在上级目录，不覆盖其库。仅用临时数据验证过。
## 已实现并验证
.NET 10 自包含 x64、Kestrel、双角色、SQLite、React TS、本地托盘、版本边与需求、标签和批量事务、草稿、RN 文本预览与实际 PDF 预览、一次发布、不可变 DOCX/XLSX/PDF 三份文件、来源追踪、文本 PDF 重新导入、在线备份。归档重复提交、重复编号、冲突批次回滚、禁止标签、普通用户不能备份均已在 tests/smoke.mjs 测试。原型 12 项全部通过。Edge 两种分辨率的五个页面和同源请求检查已通过。使用随包 OFL 中文字体和 PdfPig 输出 PDF，免外部工具。编译零警告。
## 新增但仍需验收
Excel/旧库只读预览导入、手工恢复 CLI、自动备份保留、内网 HTTPS/CIDR、升级前备份回滚、编辑关系/对账、仪表盘。升级前自动备份尚待实现。现有历史导入按页提取和匹配，需要改为逐条。
## 下一个步骤
在当前树重新运行 packaging/build.ps1、node tests/smoke.mjs、web/ui-check.mjs。用合成 XLSX 和独立旧库对导入/重复/事务做测试；在第二个数据根实际恢复备份、核对归档哈希。完善离线 ZIP（许可证、清单、操作说明）与版本升级/回滚；实际页面核对和性能压测。再推进历史 PDF 多条拆分、OCR、模板、修订链等余项。公司机器、证书、历史 PDF 版式和真实旧库需要脱敏样本验收。不可把当前发布目录称作全量验收完成。
## 续做安排
本对话五小时周期续做已启用。工作进行中勿另起并行修改；全部验收或用户叫停后结束自动化。

## 2026-12-02 迁移与恢复验证
使用合成 Excel 和独立旧版 SQLite 副本测试预览、提交和重复提交。将在线备份恢复至第二个独立数据目录，验证四条需求及已归档 PDF 的 SHA-256 与原件相同。扩展测试位于 tests/import-recovery.mjs，通过 node tests/smoke.mjs 运行。Edge 两种分辨率回归亦通过。下一步优先完善离线 ZIP 和升级前备份回滚。

## Windows x64 便携包
packaging/portable.ps1 从全新目录发布，加入操作说明、依赖清单和声明、文件 SHA-256，生成 artifacts/ReleaseNoteManager-win-x64.zip。首次归档大小 75,787,378 字节。解压到独立路径后逐文件校验，并直接对解压的 EXE 运行发布、历史 PDF、导入和异目录恢复测试，全部通过。干净 Windows、公司内网仍须验收。下次从升级前自动备份与失败回滚开始。
