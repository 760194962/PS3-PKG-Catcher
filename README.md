# PS3 PKG Catcher

[中文](#中文) | [English](#english)

## 中文

在 PS3 上点下载，电脑自动存一份同样的原版 PKG。用来备份**你自己买的** PS3 数字版游戏。

- 自动抓取 PSN 的 `.pkg` 下载地址，由电脑另外下载一份，PS3 关机也不影响
- 断点续传；关掉窗口后，下次打开会接着下；同时下 3 个
- 自动整理：一个 PKG 一个文件夹，同 Content ID 的 RAP 和下载链接（`pkg_link.txt`）放在一起，文件夹可用 No-Intro 名字
- 检查包头、大小和包尾 SHA-1，没通过的文件名以 `CHECK_` 开头
- `records.csv` 记录下载地址、Serial、Content ID、大小、CRC32 / MD5 / SHA-1 / SHA-256
- 不用安装：用 Windows 自带的 .NET Framework 4 编译器现场编译

### 用法

1. 下载本仓库并解压，双击 `start.bat`。防火墙弹窗时，允许**专用网络**。
2. PS3：设定 > 网络设定 > 互联网连接设定 > 自定义。代理服务器选"使用"，填窗口里显示的 IP，端口 `8888`，其他保持自动。
3. 在 PS3 的下载列表里点下载。文件存到 `PKG` 文件夹。
4. 用完把 PS3 的代理改回"不使用"，否则 PS3 会上不了网。

默认跳过 PS Vita 的包。要一起抓，用命令行运行 `start.bat --vita`。

### 文件夹名字

- 把 No-Intro 的 PS3 PSN DAT（`.dat`）放到 `start.bat` 旁边，会按 SHA-1 匹配，自动用收录的名字。
- 也可以在 `names.txt` 里自己填，优先于 DAT，如 `HP9000-NPHA80188_00-KJOURNEYDEM00001 = Journey (Asia) (Unlock Key)`。
- 两样都没有就用 Content ID。找不到对应 PKG 的 RAP 放在 `_RAP without PKG`。

### 备份许可证（可选，需要 CFW / HEN）

1. 在 PS3 上用 [Apollo Save Tool](https://github.com/bucanero/apollo-ps3)：User Tools > Export Licenses > Export All Licenses as .RAPs > Save .RAPs to HDD。
2. 打开 PS3 的 FTP（如 webMAN MOD），在电脑上双击 `get_rap.bat`，输入 PS3 的 IP。

它只复制已抓过的游戏的 `.rap`，不改 PS3 上的任何东西。旁边有 DAT 时，会按文件名和 SHA-1 校验 `PKG` 里的每个 RAP，标出一致、不一致或 DAT 未收录。

### 注意

- 破解过的主机登录 PSN，有被封禁的风险。
- 只用于备份自己购买的内容。不要公开分享 PKG、RAP、RIF、act.dat 或 IDPS。
- 代理只接受局域网内的连接，不解密 HTTPS，看不到你的 PSN 密码。请只在自己信任的网络里使用。
- 目前程序界面只有中文。

## English

Press download on your PS3, and your PC saves its own copy of the same original PKG. For backing up PS3 digital games **you own**.

- Catches PSN `.pkg` addresses and downloads a separate copy on the PC, so the PS3 can be switched off
- Resumes broken downloads, picks up unfinished ones after a restart, runs 3 at a time
- Sorts files: one folder per PKG, together with the RAP of the same Content ID and the address (`pkg_link.txt`); folders can use No-Intro names
- Checks the header, size and trailing SHA-1; files that fail are named `CHECK_...`
- `records.csv` keeps the address, serial, Content ID, size and CRC32 / MD5 / SHA-1 / SHA-256
- Nothing to install: it is built on the spot by the .NET Framework 4 compiler that ships with Windows

### Usage

1. Download and unzip this repository, then double-click `start.bat`. Allow **private networks** if the firewall asks.
2. On the PS3: Settings > Network Settings > Internet Connection Settings > Custom. Set Proxy Server to Use, enter the IP shown in the window and port `8888`, and leave the rest automatic.
3. Start a download from the PS3 download list. Files are saved to the `PKG` folder.
4. When you are done, set the proxy back to Do Not Use, or the PS3 will have no internet access.

PS Vita packages are skipped by default. Run `start.bat --vita` to include them.

### Folder names

- Put the No-Intro PS3 PSN DAT (`.dat`) next to `start.bat`. Packages are matched by SHA-1 and get the listed name.
- Or fill in `names.txt`, which takes priority, e.g. `HP9000-NPHA80188_00-KJOURNEYDEM00001 = Journey (Asia) (Unlock Key)`.
- With neither, the Content ID is used. RAPs with no matching PKG go to `_RAP without PKG`.

### Backing up licenses (optional, needs CFW / HEN)

1. On the PS3, in [Apollo Save Tool](https://github.com/bucanero/apollo-ps3): User Tools > Export Licenses > Export All Licenses as .RAPs > Save .RAPs to HDD.
2. Turn on FTP on the PS3 (webMAN MOD, for example), double-click `get_rap.bat` and enter the PS3's IP.

It copies only the `.rap` files of titles you have already caught, and changes nothing on the PS3. With a DAT next to it, every RAP in `PKG` is checked by file name and SHA-1 and reported as matching, not matching, or not listed.

### Notes

- Signing in to PSN on a modified console carries a risk of a ban.
- For backing up content you bought. Do not share PKG, RAP, RIF, act.dat or IDPS files.
- The proxy accepts connections from the local network only and does not decrypt HTTPS, so it cannot see your PSN password. Use it only on a network you trust.
- The program's window text is currently in Chinese only.
