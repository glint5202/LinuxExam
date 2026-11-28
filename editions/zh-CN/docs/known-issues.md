# LinuxExam 1.0.0 · 已知问题 / Known issues

本清单汇总中英文发行程序的验收结果，包含 21 类未关闭问题和 3 项格式或界面观察。编号沿用测试记录，第 17 项已关闭。本清单包含打包后确认的发现。

This release-wide list includes findings confirmed after packaging. It tracks 21 open issues and three formatting or display observations. Issue 17 was closed when the English preview guide was corrected.

## 出题与开考 / Authoring and exam start

| ID | 中文 | English |
| --- | --- | --- |
| 1 | 手写 JSON 把 `Minutes` 错写为 `Minute` 仍可发卷，时长变为默认 40 分钟；漏写小题 `Points` 会得到 0 分。Schema 与程序对部分标识的检查也有差异。发布后核对时长与分值。 | A misspelled `Minutes` property can publish a 40-minute exam. Omitting a part's `Points` can publish it with zero points. Schema and application ID checks also differ. Verify published settings. |
| 2 | 241 或 256 个 ASCII 字符的口令可以发卷，学生密码框普通键入最多 240 个字符。 | The teacher can publish with a 241- or 256-character ASCII password. Normal typing in the student field stops at 240 characters. |
| 3 | Vim 或 top 初始场景若缺少运行所需状态，仍可能发布，学生查看或刷新时出错。 | An incomplete initial Vim or top state can pass publication checks and fail when the student views or refreshes it. |
| 6 | 在已进入交互模式的场景中，旧式单条 `Command` 试运行把输入当按键。多步试运行和学生预演要求显式使用 `keys`。 | A legacy single-Command trial treats text as keystrokes in an interactive scene. Multi-action trials and student previews require an explicit keys operation. |
| 7 | 模板过滤器拼错仍可能发布，学生终端把未展开的占位符当成成功输出。 | A misspelled template filter can reach publication and produce a literal placeholder with a successful exit. |
| 8 | 复制快速命令后，副本帮助可能仍写原命令名。按帮助操作会运行原命令。 | A duplicated quick command can retain the original name in its help. Following that help can run the original command. |
| 12 | 修改已保存草稿后，教师状态栏可能仍显示上一次“已保存”提示。关闭或更换草稿时会提示未保存的修改。 | After editing a saved draft, the status bar can still show the last save message. Closing or replacing the draft prompts for unsaved changes. |
| 14 | 学生界面最多显示两位小数的满分，`0.004` 可显示为 0，实际评分保留原精度。英文版可能把 `0.999` 显示成 `1 points`。 | The student form rounds maximum points to two decimal places. A part worth 0.004 can display zero. Grading retains the original value. In English, 0.999 can display as “1 points”. |
| 15 | 教师与学生窗口顶部可能不显示试卷名中的字面 `&`，保存的标题仍保留该字符。 | The teacher and student window headings can omit a literal ampersand in the exam title. The saved title retains it. |
| 16 | 开考前填完登记项和口令，再点“检查试卷包”会清空这些输入。 | Clicking **Check exam package** again before starting clears the registration fields and password. |

## 评分 / Grading

| ID | 中文 | English |
| --- | --- | --- |
| 4 | 批量评分对部分 JSON 类型转换较宽松。字符串 `"true"` 可触发清分和清评语，字符串 `"1.5"` 可写成分数。 | Batch grading accepts some wrongly typed JSON values. The string “true” can clear a score and comment, and the string “1.5” can be stored as a number. |
| 5 | 极小负分（如 `-1e-40`）可能先被转成 0，再通过范围检查并写入。 | A tiny negative score such as `-1e-40` can underflow to zero before validation and replace an existing grade. |
| 22 | 用 `grade` 或 `grade-batch` 只传新分数会清掉已有评语。要保留评语，请同时回传。只传评语则把分数留空。 | A score-only update through `grade` or `grade-batch` clears an existing comment. Send both values to retain the feedback. A comment-only update leaves the score pending. |

## 模拟终端 / Simulated terminal

| ID | 中文 | English |
| --- | --- | --- |
| 9 | 模拟 `bash -c` 可将内部命令的标准错误混入标准输出，影响管道与重定向结果。 | A simulated `bash -c` command can send its child's error stream to standard output, changing pipeline and redirection results. |
| 10 | `ls -S` 显式列出多个文件时可能保留参数顺序；列出所在目录时按大小排序。 | With explicit file arguments, `ls -S` can retain input order. Listing the directory sorts by size. |
| 11 | `cat` 或 `head` 接收多个文件时，某个输入缺失可能使同次调用中可读文件的输出一起丢失。 | Multi-file `cat` or `head` can discard readable output when one input is missing. |
| 13 | 三行文件从首行首列输入 `/$<Enter>ndd`，模拟 Vim 删除第一行，参考 Vim 删除第二行。 | From the first column of the first line in a three-line file, `/$<Enter>ndd` deletes the first line in the simulator and the second in reference Vim. |
| 18 | 普通 `grep` 可能把加号或竖线当作扩展正则运算符，筛出更多行。匹配字面文本可用 `grep -F`。 | Plain `grep` can interpret a plus sign or vertical bar as an extended regex operator and match extra rows. Use `grep -F` for literal text. |
| 19 | `uniq reads cleaned` 把第二个文件当作输入。目标已存在时可成功退出但保留旧内容。可用 `uniq reads > cleaned`。 | `uniq reads cleaned` treats the destination as another input. It can succeed while leaving the destination unchanged. Use `uniq reads > cleaned`. |
| 20 | 对多个文件运行 `wc -l` 或 `wc -c` 时只输出分项，缺少 GNU wc 的合计行。 | Multi-file `wc -l` and `wc -c` omit the total line produced by GNU wc. |
| 21 | `sort a b` 在前一个文件末尾缺少换行时，可能把两个文件的相邻记录拼成一行。 | When the first file has no final newline, `sort a b` can join the last record of one file to the first record of the next. |

## 显示与格式 / Display and formatting

- 模拟 NVIDIA CSV 的第二列设备名含逗号时，Python 默认 CSV 读取方式可能拆错列。已验证 `skipinitialspace=True` 可处理该样例。 A comma in a device name in the second simulated NVIDIA CSV column can cause an extra field in Python's default CSV reader. The tested case parses correctly with `skipinitialspace=True`.
- CommonMark 渲染可能省略简答首尾的空行，Markdown 原文件和结构化证据保留原文。 CommonMark rendering can drop boundary blank lines in a written answer. The Markdown source and structured evidence retain them.
- 英文教师窗口缩至 870 × 620 时，题目页底部的长按钮可能需要横向滚动才能看全。中文界面在同尺寸对照中可完整显示。 At 870 × 620, the English question editor can require horizontal scrolling to read its last action button. The Chinese labels fit at that size in the workstation test.

## 已关闭 / Closed

**17 · 英文预演手册 / English preview guide.** 修订后的手册已将 `scene`、`focus`、`blur` 和 `checkpoint` 归入教师端 `preview-run`。The corrected guide lists these four diagnostic actions under the teacher's `preview-run`. The student-session action table was verified against the released program.
