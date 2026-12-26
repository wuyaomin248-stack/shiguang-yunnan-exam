# 云南省考离线知识库与题库

## 内容规模

- 2016—2026 年云南省考行测：1,225 道可评分题；
- 6 科知识卡：72 篇，覆盖政治理论、常识、言语、数量、判断、资料；
- 5 套公开申论材料与作答要求；
- 468 个去重题图文件，统一存放在 assets/；
- 5 道来源页面明确标缺失的题目排除出评分题，不用占位题冒充真题。

## 打开方式

1. 直接打开 index.html，只读浏览、搜索、练习和导出浏览器进度；
2. 从拾光 WPF 应用点击“知识库与题库”，应用会启动回环地址 `http://127.0.0.1:58461/`；
3. WPF 模式下，题库提交答案和收藏会写入原有省考 `state.json`，错题会进入原错题复习；
4. 应用重启后仍从本机档案恢复题库进度。

## 题目口径

- `scoreable: true` 表示题干、四个选项和来源答案键齐全；
- `answer-key-only` 表示来源只公开答案键，页面显示答案状态，不编造逐题解析；
- `source-explanation` 表示已经取得公开逐题解析；
- `sourceType` 明确写出考生回忆版/公开真题库；
- 题图缺失、题干明确标“正在征集”的题目排除；
- 原卷四选一按单选判分；只有数据明确标注多选时才启用多选判分。

## 数据文件

- `bank-data.js`：浏览器直接加载的单文件数据 bundle；
- `data/questions.json`：逐题结构化题目、选项、答案、题图和来源；
- `data/knowledge.json`：72 篇知识卡；
- `data/essays.json`：申论材料与作答要求；
- `data/bank-meta.json`：题量、年度、科目、解析状态和排除记录；
- `assets/manifest.json`：题图原始 URL、文件名和下载状态。

## 验收

- `powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1`：构建、selftest、复制离线题库；
- `release\ui-verify-final2\ui-verification.txt`：WPF 实际界面回归，包含知识库入口、回环服务和题库数据断言；
- 题库页面脚本用 Node `--check` 验证语法。