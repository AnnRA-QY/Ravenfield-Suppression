# Suppression AI —— 让 AI 能被压制

> Ravenfield 的 AI 在枪林弹雨里像没事人一样，顶着机枪一路冲过来。
> 这个插件给每个 AI 加一条「压制值」：子弹从身边飞过、炮弹在脚边炸开、队友倒在旁边，
> 都会让它越来越撑不住——**先蹲、再停火、最后往后退**。

---

## 装法（三步）

1. **先装 BepInEx 5.4.x（win_x64 版）**，解压到游戏根目录
   （解压后应该能看到 `Ravenfield\winhttp.dll` 和 `Ravenfield\BepInEx\`）
2. **跑一次游戏**，退出。这时 `BepInEx\plugins` 才会生成
3. 把 `SuppressionAI.dll` 放进 **`Ravenfield\BepInEx\plugins\`**
4. 再进游戏。**打开 `BepInEx\LogOutput.log`，搜 `Suppression AI`** ——
   看到 `Suppression AI v4.x loaded` 就说明装好了

> 想直接拖滑条调参数？再装一个 **BepInEx.ConfigurationManager**，
> 进游戏按 **F1** 就能改所有数字，改完立刻生效。

---

## 它到底做了什么

### 压制值（0 – 100）
每只 AI 身上有一个 0 到 100 的数，会自己往下掉（默认每秒 −10）。

| 区间 | 行为 |
|---|---|
| 0 – 39 | 正常 |
| 40 – 49 | 蹲下 |
| 50 – 69 | 蹲下 **＋ 停火** |
| 70 – 100 | 蹲下 ＋ 停火 **＋ 往火力反方向撤、找掩体** |

**压制值怎么涨：**

- **子弹从身边擦过** —— 越贴着它飞涨得越多（贴脸一次 +9 左右）
- **同伴倒在附近** —— 12 米内，越近越狠（贴脸 +45）
- **炮弹／手雷在身边炸开** —— 16 米内，按平方衰减（贴脸 +85，直接打满）
- **重机枪朝它这个方向扫** —— 14 米内的弹道旁边都算

### AI 精度削弱
原版 AI 的枪像激光。现在 AI 开枪时的散布会乘一个系数（默认 **×2.2**），
**被压制时再乘 1.5** —— 它越慌，打得越不准。**玩家的枪不受影响。**

### 固定机枪会「扫射」
站在固定机枪后面的 AI，不再是对着一个点打，而是左右来回扫一条线
（默认每 0.35 秒换一个点、最多偏 7 度；被压制时偏得更多）。

### AI 会去坐空着的机枪
每隔几秒，把附近闲置的 AI 送到空着的固定机枪上，别让机枪位一直空着。

---

## 配置项（F1 面板或 `BepInEx\config\jiuli.ravenfield.suppressionai.cfg`）

| 组 | 键 | 默认 | 说明 |
|---|---|---|---|
| General | Enabled | true | **总开关**，关掉等于没装 |
| Detection | Radius | 6 | 子弹横向多近算「擦过」（米） |
| Detection | MaxRange | 70 | 多远的子弹不管（米） |
| Detection | ScanInterval | 0.03 | 多久扫一次子弹（秒） |
| Level | GainPerRound | 9 | 贴脸一发加多少 |
| Level | DecayPerSecond | 10 | 每秒掉多少 |
| Thresholds | Crouch | 40 | 多少分开始蹲 |
| Thresholds | HoldFire | 50 | 多少分开始停火 |
| Thresholds | Retreat | 70 | 多少分开始往后撤 |
| Behaviour | ProneChance | 0.7 | 趴下的概率 |
| Behaviour | SeekCover | true | 找不找掩体 |
| Accuracy | AISpreadMultiplier | 2.2 | AI 散布倍数（1 ＝ 原版） |
| Sweep | SweepAngle | 7 | 机枪扫射偏多少度 |
| DeathShock | Amount | 45 | 同伴死亡的冲击 |
| Blast | Amount | 85 | 爆炸的冲击 |
| ManGuns | Interval | 4 | 几秒送一个人上机枪 |

---

## 想调得更狠 / 更轻

- **太频繁地趴下** → 把 `ProneChance` 降到 0.4 左右
- **AI 还是太准** → `AISpreadMultiplier` 调到 3.0
- **AI 太怂、不敢打** → `HoldFire` 调到 65、`Retreat` 调到 85
- **性能不行** → `ScanInterval` 调回 0.08（扫描频率降一半，精度换帧数）

---

## 卸载

删掉 `BepInEx\plugins\SuppressionAI.dll` 就干净了。
**游戏本体一个字都没改过**（全部是运行时用 Harmony 挂的勾子）。

---

## 问题排查

| 现象 | 原因 |
|---|---|
| 进游戏没反应 | 看 `LogOutput.log` 有没有 `Suppression AI v4.x loaded`；没有就是 DLL 没放对位置 |
| 有那行但 AI 不变 | `Enabled` 被关了，或者 `Detection\Radius` 调得太小 |
| 游戏卡 | `ScanInterval` 调大（0.08 ～ 0.12） |
| AI 站着不动 | `Crouch` 阈值调太低，或者压制值衰减太慢 |

---

## 作者

安然（Ravenfield 玩家）／小玖（写代码的那位）。
发现问题请附 `BepInEx\LogOutput.log`，谢谢。
