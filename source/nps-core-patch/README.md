# 定制 NPC 核心源码说明

本目录中的 exit.go 对应上游 nps 项目 internal/coreproto/session/exit.go。

修改内容只在 clientSession.serveLink 中加入访客连接日志，输出 src_ip、src_port、target、network。

应用通过 [访客] 前缀解析这类日志，不依赖 nps 服务端日志接口或管理员账号。

## 从上游重新构建 NPC

1. 检出上游 nps v0.35.6 源码。
2. 用本目录 exit.go 覆盖 internal/coreproto/session/exit.go。
3. 使用 Go 1.27+：

```bash
go build -trimpath -ldflags "-s -w" -o npc.exe ./cmd/npc
```

4. 将 npc.exe 放入发布包 core 目录。

上游：https://github.com/djylb/nps
