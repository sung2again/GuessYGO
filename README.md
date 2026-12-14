# 游戏王猜卡局

一个可供 2–8 人局域网同玩的 Unity 猜卡游戏。打开 `Assets/Scenes/MainScene.unity` 后点 **Play**，或用 Unity 6000.3.5f2 的 **Build Profiles** 构建桌面客户端。

## 一起开局

1. 第一位玩家输入昵称并创建房间。复制大厅里的 IPv4 地址，通过局域网分享给其他玩家。有多个网卡时，可以切换到同伴所在网段的地址。
2. 其他玩家在同一 Wi-Fi 或有线局域网内启动客户端，选择 **加入房间**，填入自己的昵称和房主地址。游戏使用 TCP 37428。若连不上，检查系统防火墙和路由器的客户端隔离设置。同一台机器可以开两个客户端，用 `127.0.0.1` 测试。连接时可以取消，客户端会在本机记住上次成功入房的昵称和加入地址。
3. 房主可在 5–8 轮中选择轮数，默认 5 轮。至少两人入座即可开局，无需等待在线卡池。房主可移出玩家、提前翻牌或结束本局。房主离开时关闭房间。
4. 每轮只能看到其他人的卡。点击卡图可放大。搜索自己那张牌的卡名、别名或关键词，从候选列表选择后提交，也可选择跳过。完全匹配且只有一张候选时，可以直接提交。输入框可用上下键挑选候选，回车确认选中后再提交。每人每轮提交一次，大家提交后自动翻牌。答对得 1 分。房主推进到下一轮，最后一轮翻牌后进入结算。

对局开始后，新玩家可等房主返回大厅再加入。

## 热门卡池

建房时优先使用已就绪的在线热门卡池。首次更新尚未完成或无法联网时，直接使用内置快照。大厅会显示卡池来源。每个房间随机选取 64 张有对应卡图的牌，房间创建后保持不变。返回同一房间大厅重开时会重新洗牌，一局内不会发出重复的卡。

进入首页后，客户端在后台按 YGOPRODeck 的本周浏览数 `viewsweek` 排序，从百鸽补齐资料并去重，最多保留 96 张符合条件的 OCG 卡作为搜索候选。已有卡图直接复用，缺失的卡图从百鸽下载。至少 64 张牌可用后才更新内存缓存，供新建房间使用。更新成功后 30 分钟、失败后 5 分钟可在首页再次更新，失败时保留上一次可用的卡池。联机时房主只向玩家发送当前可见的在线卡图，加入房间只需局域网连接。

- [YGOPRODeck API 文档](https://ygoprodeck.com/api-guide/)
- [百鸽 API 文档](https://ygocdb.com/api)

## 一键打包 Android APK

使用 Unity 6000.3.5f2，安装 Android Build Support、SDK、NDK 和 OpenJDK。保存场景、退出播放模式，保持 MainScene 中的 **Resource Server Url** 为空，点击 **GuessYGO → 构建工具 → 一键构建 Android APK**。

工具会切换到 Android，用时间戳生成 YooAsset 资源版本，按 `LegacyBuildPipeline`、LZ4 和 `ClearAndCopyAll` 重建 `Assets/StreamingAssets/yoo/GuessYGO/`，再清理 Player 构建缓存并打包 MainScene。该目录仅用于生成的资源。构建结束后编辑器保持 Android 平台。

成功后会定位到 `Builds/Android/<时间戳>/GuessYGO.apk`。工具沿用项目签名设置，临时启用联网权限、关闭 AAB 和 Gradle 工程导出。它会检查资源构建报告、清单校验码、Bundle 和 APK 内的资源。失败时查看 Console，校验未通过的安装包会标为 `.apk.failed`。

- **构建 Android 资源包** 只更新内置资源和构建报告。
- **仅构建 Android APK** 适合只改了代码的情况。需要保留对应的 Android 资源和 `Bundles/Android/GuessYGO/` 下的版本报告。更新图片、字体或卡池后请使用一键构建。
- **打开构建输出目录** 用于查看历次打包结果。

Unity 原生 **Build Profiles → Build** 仍按原流程工作，不会触发上述菜单。命令行构建可向 Unity 传入 `-batchmode -quit -projectPath "<项目路径>" -buildTarget Android -executeMethod GuessYGO.Editor.AndroidBuilder.Build`。

## 启动资源与后台下载

直接在编辑器打开 MainScene 并 Play 时，YooAsset 会使用编辑器模拟下载。启动页使用随客户端提供的标题字体，进度按本次需要下载的字节计算。首页字体、插画和内置卡池就绪后进入 Home，内置卡图随后后台下载。联机房间传来的卡图继续使用原有传输方式。

构建客户端时，在 YooAsset 的 **Bundle Builder** 中选择当前目标平台、`GuessYGO` 包和 `LegacyBuildPipeline`。离线发布时选择 `ClearAndCopyAll`，先构建资源包，再构建 Player。切换目标平台后需要重新构建该平台的资源包。

启用远端下载时，选择首包拷贝选项 `None`，将该平台的版本文件、清单、哈希文件和 bundle 发布到同一目录。将 MainScene 中 GuessYGOApp 的 **Resource Server Url** 设为这个目录的 HTTPS 地址，再构建 Player。可在编辑器填写该地址验证真实下载。远端版本号每次发布应递增或使用新的唯一值；客户端复用已下载的文件。
