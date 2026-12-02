# v1.2.0 发布物指纹（盘上回读，非手写）

生成脚本：`work\make-release-120.ps1`。构建 = 当前 `src\*.cs` + `app.manifest`（version 1.2.0.0）用系统 csc 重编译；
selftest 输出 `SELFTEST_ALL_OK`。本文件所有字节数与 SHA256 均由 `Get-Item` / `Get-FileHash` 当场读取。

| 产物 | 字节数 | SHA256 | mtime |
|---|---|---|---|
| dist\sginput_purify.exe | 68096 | 5e77d3d5912dde5258c2a632d9cd2e8fb95ecfcd2b9a0a19d8c1091799edc189 | 2026-12-03 00:11:39 |
| release\sginput_purify-1.2.0.zip | 763304 | ecf937e33eabb46569fe0f0b8a292242ec58cd15e673b0cbe25e6558c7fcdeeb | 2026-12-03 00:11:41 |
| release\pkg\sginput_purify.exe | 68096 | 5e77d3d5912dde5258c2a632d9cd2e8fb95ecfcd2b9a0a19d8c1091799edc189 | 2026-12-03 00:11:39 |
| README.md | 7874 | b0663a1abe1cae63aac487d9e1df5883ce75586139554847724a100b98bf365d | 2026-12-03 00:11:13 |
| docs\images\scan.jpg | 224156 | df3e64e025ed41d96650a281bb1771521f11d6150781bfab838f761c277e8de5 | 2026-12-02 22:57:38 |
| docs\images\purify-plan.jpg | 522282 | 4d810b99744967c215ddcc47aed12d278a45b490300bd2ecdf59c00e3763dbe2 | 2026-12-02 23:52:10 |
| src\Scan.cs | 26744 | 7be6207366325b9d9303b3fe314d516a6a7479e617bdef7bcd2affe977ba4924 | 2026-12-02 23:57:30 |
| src\Apply.cs | 45943 | dfd5db270bb5a8a62e4031fb18683c6192ab167ecc816be7401235c017899fc8 | 2026-12-02 23:57:30 |
| app.manifest | 801 | 85514aa29cf884d4a49cda3d823f790744190ca53aa10c241762dff16f2d1efe | 2026-12-03 00:11:13 |

## v1.2.0 相对 v1.1.0 的变化

- `--block-network` 修复两处缺陷：防火墙出站规则改为幂等（不再叠加同名规则）；`--keep-cloud` / `--keep-tool` 现在会抑制对应阻断；组件不在原位也下预防性规则（回潮即拦），且 `appDir` 为空时不再生成相对路径垃圾规则。
- 处置台账统一到机器级 `C:\ProgramData\SogouInputPurify\purify-manifest.json`（换目录运行不再分叉）。
- `verify` 判据修正。
- README 第二张运行截图换为真实净化计划图（真实 JPEG）。

已知边界：防火墙规则按程序绝对路径匹配，搜狗换版本号目录后旧规则不覆盖新路径（重跑 `purify --block-network` 即可）；
重启兜底的搬离效果与中完整性桌面的 UAC 弹窗仍需用户动手验收。

