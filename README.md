# 丝线动画 × 羞耻与欲望：手部遮挡兼容

- **中文名**：丝线动画 × 羞耻与欲望：手部遮挡兼容
- **packageId**：`gnh.cn.cys.seric.sd.handcompat`
- **版本**：1.2.0（仅 RimWorld 1.7 / .NET 10，不伪造 1.6；最终 DLL 12,800 B，SHA-256 `97FD3EA1D9C363AFC44524F1A4542ECD5CF01390D7132B8414C31A2FB3656B8D`）
- **作者**：大赢经直插白皮赢道（AI 辅助编写：DeepSeek 汐蓝）
- **仓库**：[GitHub](https://github.com/1579486875/GNH-SericSDHandCompat) · [GitGud 镜像](https://gitgud.io/1579486875/GNH-SericSDHandCompat) · [GitLab 镜像](https://gitlab.com/gnh-cn-group/GNH-SericSDHandCompat)
- **许可证**：[MIT](LICENSE)

## 解决什么

同时启用「丝线动画前置库 · Seric for RimWorld」与「[OWL] 羞耻与欲望：暴露」的人物遮挡隐私部位手部后：
- S&D 会为 `SD_CoverBody` 的单手/双手档绘制静态 `HandCircle` 手节点（1～2 只）；
- Seric 又会为同一个殖民者绘制自己的圆手贴图（正面 2 只）；
- 两套叠加于是出现 3 只手或 4 只手。

## 安装

1. 保持上游 Harmony、Seric、羞耻与欲望：核心／暴露及 RimJobWorld 已启用。
2. 将仓库（或发行包）放到 RimWorld Mods\GNH-SericSDHandCompat，在模组列表启用本补丁并排在上述依赖之后。
3. 本模组只声明 RimWorld 1.7（.NET 10）；1.6 请勿强行启用。

## 本兼容补丁怎么做（v1.2.0 动画接管版）

1. **从来源侧抑制重复层**：`PawnRenderNodeWorker_CoverHand.CanDrawNow` 前缀在「S&D 遮挡手激活（showHands、体模检测、SD_CoverBody 档位）」且「Seric 本帧场景可画手（Seric 自己的 HandPass.OnMap、非肖像/雕像/缓存/死亡/游泳等 flags）」时返回 false，让 S&D 静态手节点不进入渲染队列。它在 PreDraw 阶段调用早于 Seric 的 Begin，所以采用独立判定，不依赖同帧标记。
2. **Seric 的手本体接管**：Harmony 后缀 `SericRimWorld.HandPass.Begin` 标记接管档位；前缀 `HandPass.Finish` 在原 Finish 绘制前临时改写 Seric 正常每帧重建的 `positions/axes/present/anchors/flipped/SideView`：
   - 单手下体（`hediffOneHandBottom`）：一只 Seric 手移到 S&D `HandOffsets` 下体遮挡坐标；
   - 单手胸口（`hediffOneHandTop`）：一只 Seric 手移到 S&D 胸部遮挡坐标（使用 S&D 真正使用的乳房发育严重度选体型桶）；
   - 双手（`hediffTwoHand`）：Seric 两只手分别负责下体与胸口。
3. **配套遮挡动画**：在下体/胸口坐标上叠加不同频率的正弦覆护摆动与手腕倾角——下体手缓慢左右摩挲、胸口手随呼吸轻覆起伏、双手档错频不同步。材质、骨骼骨架、皮肤/衣物着色仍全部走 Seric 原绘制管线，贴图只用 Seric 自己的圆手。
   - **背身（朝北）专门处理**：胸口手强制不画（S&D 原版在北向也不显示上手）；下体手回到 Seric 原生身体后层高度 `−4`，中心从 S&D 下体遮挡坐标向剪影外下缘偏移约 `0.055` 格，横向/纵向摩挲幅度减半再叠加该偏移，只让身体剪影外露出小段指尖弧度，避免整只圆手压在背后。
   - 正面高度 `86`、侧面 `85`；坐标来自 S&D `HandOffsets`，胸口仍用真实乳房发育严重度分桶。
4. **自动让路**：任一模组类型/字段不存在则静默不装；Seric 本帧不画手（远景、肖像、床、爬行等）或人物缺手（双手档需两手均在）时不标记接管，S&D 原静态手照常绘制；只有 `showHands=false` 或无遮挡 Hediff 时不干预；异常只告警一次并退回原渲染。原 Seric 手指南/活动动画、S&D 的数值、Hediff、设置与检测逻辑均不改。

## 兼容范围之外

- 其他已装 RJW 动画包（RJW Animations 2.0 核心、SeXtra2、Hawk/ElToro/犬科等）经安装目录/DLL/Def 初查为整身关键帧贴图或动物交配动画，不独立绘制第二套人手节点，因此没有本问题所需的直接叠加对象；未在未证实情况下加入猜测性补丁。
- Seric 自带“Show Me Your Hands”兼容桥；本补丁沿用其不重复画手的原则，未替换/覆盖其已有桥接。
- S&D 静态手节点在前置渲染阶段被抑制仅当 Seric 真正能画手；如果上游改变 `HandPass` 成员名、手部绘制架构或 S&D 坐标表签名，本补丁会记录一次并让路，不修改第三方。

## 构建与部署

- 源码：`Source/SericSDHandCompat.cs`；工程：`Source/GNH.SericSDHandCompat.csproj`；输出：`Assemblies/GNH.SericSDHandCompat.dll`。
- 引用：Assembly-CSharp、0Harmony、UnityEngine.CoreModule/UnityEngine、ShameAndDesire.Core、ShameAndDesire.Exposure、RJW（全部 Private=false，不随仓库分发第三方）。
- 构建命令（需 .NET 10 SDK；本机默认路径可直接构建）：

`powershell
dotnet build Source\GNH.SericSDHandCompat.csproj -c Release
# 其它机器：覆盖第三方引用目录，勿把第三方 DLL 提交进仓库
dotnet build Source\GNH.SericSDHandCompat.csproj -c Release -p:GameDir=<RimWorld目录> -p:RefDir=<含0Harmony/UnityEngine/RJW.dll的目录>
`

- 实际部署到 Mods\GNH-SericSDHandCompat 并在 ModsConfig.xml 启用。

## 验证记录

- 2026-12-17 构建 0 警告 0 错误；交付 DLL 12,800 B，SHA-256 97FD3EA1D9C363AFC44524F1A4542ECD5CF01390D7132B8414C31A2FB3656B8D，仓库与部署哈希一致。
- 新版 Seric 环境实机安装并真实触发接管；主人逐向实拍验收：正面、侧面正常；背身胸口无手，只在下体外露小截指尖。
- 普通模式长跑跨越 2026-12-17 21:42:52 至 2026-12-18 07:08:25；涉及本模组的 ERROR 为 0。
- 机制与让路边界见 [兼容与自动让路说明](docs/兼容与自动让路说明.md)，版本变化见 [CHANGELOG](CHANGELOG.md)。
