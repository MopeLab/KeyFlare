# KeyFlare

**极致轻量的通用 LLM API 蜜罐。** 在授权测试中，把客户端的 API 地址指向 KeyFlare，给不同投放位置分配独立的诱饵 Key。客户端用这些 Key 查询模型或发起生成请求时，你可以在管理面板里看到哪把 Key 被使用、调用了什么接口、请求来自哪里。

KeyFlare 使用 ASP.NET Core 11 和 SQLite，一个应用进程同时提供模拟 API、管理面板和告警投递。三种协议都在本地返回固定响应，无需配置上游模型或供应商账号。诱饵 Key 的观测范围是发往此实例的请求。

## 部署

### 容器部署

容器镜像发布到 GitHub Container Registry，平台为 `linux/amd64`。可使用 `latest` 获取主分支的最新镜像，也可用完整 Git 提交 SHA 固定版本。如果包是私有的，请先用有读取权限的账号登录 `ghcr.io`。[GitHub 容器包](https://github.com/MopeLab/KeyFlare/pkgs/container/keyflare)

```shell
docker pull ghcr.io/mopelab/keyflare:latest
docker run -d --name keyflare --restart unless-stopped -p 127.0.0.1:5000:8080 -v keyflare-data:/app/App_Data ghcr.io/mopelab/keyflare:latest
docker logs keyflare
```

首次启动时，从日志中的 `KeyFlare AdminPasswd:` 一行取得密码，然后访问 [本机管理面板](http://127.0.0.1:5000/admin)。更新镜像、重建容器时继续挂载 `keyflare-data`，以保留 SQLite 数据。宿主机上的 Nginx 可将请求转发到 `127.0.0.1:5000`。

#### 挂载宿主机目录

KeyFlare 会自动创建 `/app/App_Data/keyflare.db`。如果使用 `./App_Data:/app/App_Data`，Docker 会用宿主机目录覆盖镜像内准备好的目录。容器以非 root 用户（UID `1654`）运行，该用户需要对挂载目录及已有的数据库文件有写权限。SQLite 还会在数据库旁创建 `-wal`、`-shm` 文件。[Docker 绑定挂载说明](https://docs.docker.com/engine/storage/bind-mounts/#bind-mounting-over-existing-data)

在标准 Linux Docker 环境下，为首次部署的空目录设置权限，再启动容器：

```sh
mkdir -p ./App_Data
sudo chown 1654 ./App_Data
sudo chmod u+rwx ./App_Data
docker run -d --name keyflare --restart unless-stopped -p 127.0.0.1:5000:8080 \
  --mount "type=bind,src=$PWD/App_Data,dst=/app/App_Data" ghcr.io/mopelab/keyflare:latest
```

如果容器已按此路径挂载且因 `SQLite Error 14: unable to open database file` 启动失败，修正对应宿主机目录权限后执行 `docker restart keyflare`。也可通过 `docker inspect keyflare --format '{{json .Mounts}}'` 核对挂载来源、目标和读写状态。使用 Docker Desktop 或不需要直接访问宿主机目录时，优先使用上面的命名卷示例。

### 下载发行包

1. 在目标机器上安装对应平台的 **ASP.NET Core Runtime 11.0（x64）**。运行 `dotnet --list-runtimes`，确认列表中有 `Microsoft.AspNetCore.App 11.0.x`。[.NET 11 下载页](https://dotnet.microsoft.com/download/dotnet/11.0)
2. 打开 [Publish 工作流](https://github.com/MopeLab/KeyFlare/actions/workflows/publish.yml)，选择一次成功运行，从 **Artifacts** 下载 `KeyFlare-linux-x64` 或 `KeyFlare-win-x64`。解压一次，保留整个目录，包括 `wwwroot` 和 SQLite 本机库。
3. 在含有 `KeyFlare.dll` 的目录打开终端。Linux 和 Windows 均可用以下命令启动：

   ```shell
   dotnet KeyFlare.dll --urls http://127.0.0.1:5000
   ```

4. 首次启动时，从控制台的 `KeyFlare AdminPasswd:` 一行取得初始密码。打开 [本机管理面板](http://127.0.0.1:5000/admin)，输入密码即可登录。以后启动会沿用数据库中的密码，面板底部支持改密。

该示例监听本机回环地址。向其他机器提供 API 时，可通过 HTTPS 反向代理转发到这个地址。客户端应使用代理的公开域名，管理员从同一域名的 `/admin` 登录。

### Cloudflare CDN → Nginx → KeyFlare：透传客户端 IP

以下示例假设 Cloudflare 直接回源到 Nginx，Nginx 与 KeyFlare 位于同一台机器，KeyFlare 只通过 `127.0.0.1:5000` 提供服务。调用详情的「连接来源 IP」记录 KeyFlare 直接看到的地址，「客户端 IP」按可信转发头解析。

1. 为公开域名启用 Cloudflare 代理（橙云），保留 `CF-Connecting-IP` 请求头。要保留原始 IPv6 地址，请将 **Pseudo IPv4** 设为 **Off** 或 **Add Header**；**Overwrite Headers** 会将该头替换为伪 IPv4。[Cloudflare 请求头说明](https://developers.cloudflare.com/fundamentals/reference/http-headers/#cf-connecting-ip)
2. 确认 Nginx 启用了 `http_realip_module`（可用 `nginx -V 2>&1` 查看编译参数）。创建 `/etc/nginx/cloudflare-realip.conf`，将 Cloudflare 官方 IPv4、IPv6 列表中的**每一个网段**各写成一行 `set_real_ip_from 网段;`。下面的 Bash 命令会生成并安装该文件；官方列表变更时重新生成并重载 Nginx。[IPv4 网段](https://www.cloudflare.com/ips-v4/) · [IPv6 网段](https://www.cloudflare.com/ips-v6/) · [Nginx Real IP 模块](https://nginx.org/en/docs/http/ngx_http_realip_module.html)

   ```bash
   (
     set -e
     tmp=$(mktemp -d)
     trap 'rm -rf "$tmp"' EXIT
     for family in v4 v6; do
       curl -fsSL "https://www.cloudflare.com/ips-$family/" -o "$tmp/$family"
       test -s "$tmp/$family"
     done
     awk 'NF {printf "set_real_ip_from %s;\n", $1}' "$tmp/v4" "$tmp/v6" > "$tmp/realip.conf"
     sudo install -m 0644 "$tmp/realip.conf" /etc/nginx/cloudflare-realip.conf
   )
   ```

3. 在该域名已有的 HTTPS `server` 块中加入以下指令。若已有 `location /`，将代理指令合并进去。只有来自上述可信网段的连接才能通过 `CF-Connecting-IP` 改写 `$remote_addr`。转发时覆盖 `X-Real-IP` 和 `X-Forwarded-For`，避免把访客自行填写的地址当成观测结果。

   ```nginx
   include /etc/nginx/cloudflare-realip.conf;
   real_ip_header CF-Connecting-IP;

   location / {
       proxy_pass http://127.0.0.1:5000;
       proxy_set_header Host $host;
       proxy_set_header X-Real-IP $remote_addr;
       proxy_set_header X-Forwarded-For $remote_addr;
       proxy_set_header CF-Connecting-IP "";
       proxy_set_header CF-Connecting-IPv6 "";
   }
   ```

   这个示例由 Nginx 验证 Cloudflare 来源，再通过 `X-Real-IP` 转发结果。如果 Nginx 的入口通过防火墙限定为 Cloudflare 回源网段，可移除两条清空 `CF-Connecting-*` 的指令以保留 Cloudflare 原始头，此时 KeyFlare 会优先使用有效的 `CF-Connecting-IP`。允许公网直连 Nginx 时，应保留清空指令，避免访客自行提供 Cloudflare 头。

4. 在 KeyFlare 服务的环境中将 `KeyFlare__TrustedProxies__0` 设为面板中「连接来源 IP」所示的代理地址，再重启应用。原生同机部署通常是 `127.0.0.1`。如果容器通过宿主机的回环端口接收 Nginx 请求，容器看到的地址可能是 `172.17.0.1` 或 `::ffff:172.17.0.1`，此时填 `172.17.0.1`。对于 Docker Compose，把该变量放在服务的 `environment` 下，并将 Kestrel 端口仅发布到宿主机回环地址，避免客户端绕过 Nginx。
5. 运行 `sudo nginx -t && sudo nginx -s reload`。从已知公网出口的客户端，通过**启用了 Cloudflare 代理的域名**发起一次模型列表请求。

   ```bash
   curl 'https://你的域名/v1/models' -H 'Authorization: Bearer <诱饵Key>'
   ```

   打开管理面板中的新调用，核对「客户端 IP」是否与客户端公网出口一致。如果仍显示 Docker 网关或回环地址，核对可信代理配置和「原始请求头」里的 `X-Real-IP`。如果 `X-Real-IP` 显示 Cloudflare 边缘地址，检查可信回源网段是否已加载，以及 Cloudflare 是否传入了 `CF-Connecting-IP`。

### 从源码运行

在安装了 .NET 11 SDK 的环境中，进入仓库根目录后执行：

```shell
dotnet run --project KeyFlare.csproj --urls http://127.0.0.1:5000
```

## 配置

| 环境变量 | 用途 | 示例 |
| --- | --- | --- |
| `ASPNETCORE_URLS` | Kestrel 监听地址，也可用启动参数 `--urls` 指定 | `http://127.0.0.1:5000` |
| `KeyFlare__Database` | SQLite 文件路径，默认是应用内容根目录下的 `App_Data/keyflare.db` | Linux：`/var/lib/keyflare/keyflare.db`；Windows：`D:\KeyFlareData\keyflare.db` |
| `KeyFlare__TrustedProxies__0` | 信任的直连代理 IP。默认空，可用 `__1`、`__2` 等添加地址 | `127.0.0.1` 或实际观测到的 Docker 网关地址 |

Linux 可用 `export KeyFlare__Database=/var/lib/keyflare/keyflare.db`，PowerShell 可用 `$env:KeyFlare__Database = 'D:\KeyFlareData\keyflare.db'`，再启动应用。运行账户需要数据库目录的读写权限。更新发布文件时沿用同一数据库路径，即可继续使用已有密钥、管理密码、告警渠道和调用记录。数据库包含完整诱饵 Key、原始请求头及正文，应限制文件访问权限。

### 诱饵密钥与告警

在管理面板的 **诱饵密钥** 中填写投放标签（例如 `staging-agent`），选择密钥外观和数量，再点击 **生成密钥**。点击列表行可查看完整 Key、创建时间、调用次数和逐条请求详情。吊销后该 Key 的请求会被拒绝，恢复后可继续使用原值。

在 **告警渠道** 中选择接收方式并填写地址。远端渠道使用 HTTPS，本机联调也支持回环 HTTP 地址。

| 渠道 | 接收地址与行为 |
| --- | --- |
| Bark | 填写包含设备 Key 的推送地址，如 `https://api.day.app/<设备Key>`。消息包含密钥编号、协议、接口和命中时间。 |
| Webhook | 填写接收 JSON POST 的地址。请求包含 `id`、`keyId`、`time`、`protocol` 和 `endpoint`，接收端返回 HTTP 2xx 即表示送达。 |

模型列表查询只记录命中。生成请求命中启用的诱饵 Key 时，会为当时配置的每个渠道排队告警。投递失败会自动重试，最多尝试四次，可在调用记录中查看结果。

## 客户端接入

以下路径相对于 KeyFlare 的服务地址。支持的生成接口均提供固定文本和流式模拟响应。

| 协议 | 模型列表 | 生成接口 | 诱饵 Key 的位置 |
| --- | --- | --- | --- |
| OpenAI | `GET /v1/models` | `POST /v1/chat/completions`、`POST /v1/responses` | `Authorization: Bearer <Key>` |
| Anthropic | `GET /v1/models` | `POST /v1/messages` | `x-api-key: <Key>` |
| Google Gemini | `GET /v1beta/models` | `POST /v1beta/models/{model}:generateContent`、`:streamGenerateContent` | `x-goog-api-key: <Key>` 或查询参数 `key` |

Gemini 同时支持 `/v1/models` 前缀。OpenAI 兼容客户端通常将 Base URL 设为 `https://你的域名/v1`。可先用下面的 Bash 示例验证一次生成调用，将占位符替换为面板生成的 Key：

```bash
curl http://127.0.0.1:5000/v1/chat/completions \
  -H 'Authorization: Bearer <诱饵Key>' \
  -H 'Content-Type: application/json' \
  -d '{"model":"gpt-4o","messages":[{"role":"user","content":"hello"}]}'
```

收到模拟回复后，在面板 **调用记录** 中点击刷新，再打开对应记录，可查看请求模型、输入文本、User-Agent、请求头、原始请求体及来源 IP。对于 Cloudflare 边缘节点或配置过的可信代理，KeyFlare 优先解析有效的 `CF-Connecting-IP`。对于可信代理，其次读取有效的 `X-Real-IP`。其余情况下使用直连来源 IP。
