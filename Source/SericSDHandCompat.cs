// 丝线动画 × 羞耻与欲望：遮挡手由 Seric 手部动画原位接管（仅 1.7）
// 设计：GNH；AI 辅助编写（DeepSeek 汐蓝），人工审查与实机验证由作者完成。
// 保意图：不改第三方任何文件/数值/Hediff/设置；只在遮挡手将绘制的帧里：
//   ① 让「羞耻与欲望：暴露」暂停绘制它原本的静态 HandCircle 手节点；
//   ② 在 Seric 的 HandPass.Begin 之后标记接管，并在同一帧 Finish 绘制前，
//      把 Seric 自己的圆手目标位置改到 S&D 提供的遮挡坐标，再叠加轻微遮挡呼吸/摩挲动画。
// 自动让路：两模组类型/字段缺失、手部缺失（双手档需双手齐全）、Seric 本帧不画手或远景关闭时，
// 均不接管，原渲染继续工作；运行异常只报一次并退回原渲染。
using System;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using ShameAndDesire;
using ShameAndDesire.Detection;
using ShameAndDesire.Exposure;
using UnityEngine;
using Verse;

namespace GNH.SericSDHandCompat
{
    /// <summary>模组入口：不依赖 [StaticConstructorOnStartup] 扫描，确保启动即执行并留中文自检日志。</summary>
    public class SericSDHandCompatMod : Mod
    {
        public SericSDHandCompatMod(ModContentPack content) : base(content)
        {
            CoverHandRuntime.TryInstall();
        }
    }

    internal static class CoverHandRuntime
    {
        private const string HarmonyId = "gnh.cn.cys.seric.sd.handcompat";
        private static readonly object Sync = new object();
        private static bool enabled;
        private static bool failedOnce;
        private static bool firstTakeoverLogged;

        // 以下均为 Seric 内部成员（只读/仅在原 Begin 每帧重建的数组上临时覆盖）。
        private static MethodInfo handPassOnMap;
        private static object[] onMapArgs;
        private static object onMapZoomArg;
        private static Func<object, bool> getDrawHands;
        private static Func<object, Pawn> getPawn;
        private static Func<object, Vector3> getCenter;
        private static Action<object, bool> setSideView;
        private static FieldInfo positionsField;
        private static FieldInfo axesField;
        private static FieldInfo presentField;
        private static FieldInfo anchorsField;
        private static FieldInfo flippedField;

        // 每帧 HandPass.Begin 之后写入；同帧 S&D 手节点 CanDrawNow 与 Finish 都读取。
        [ThreadStatic] private static Pawn takeoverPawn;
        [ThreadStatic] private static int takeoverFrame;
        [ThreadStatic] private static int takeoverKind; // 0=仅下体，1=仅胸口，2=双手
        [ThreadStatic] private static float takeoverSeverity;
        [ThreadStatic] private static int takeoverFacing;

        internal static void TryInstall()
        {
            try
            {
                Type handPass = AccessTools.TypeByName("SericRimWorld.HandPass");
                Type sdWorker = AccessTools.TypeByName("ShameAndDesire.Exposure.PawnRenderNodeWorker_CoverHand");
                if (handPass == null || sdWorker == null)
                {
                    Log.Message("[GNH 丝线×羞耻手部兼容] 未同时检测到 Seric 与羞耻与欲望：暴露，静默让路。");
                    return;
                }

                MethodInfo begin = AccessTools.Method(handPass, "Begin");
                MethodInfo finish = AccessTools.Method(handPass, "Finish", Type.EmptyTypes);
                MethodInfo canDraw = AccessTools.Method(sdWorker, "CanDrawNow", new[] { typeof(PawnRenderNode), typeof(PawnDrawParms) });
                handPassOnMap = AccessTools.Method(handPass, "OnMap");
                if (handPassOnMap != null && handPassOnMap.GetParameters().Length == 2)
                {
                    onMapZoomArg = Enum.ToObject(handPassOnMap.GetParameters()[1].ParameterType, 2);
                    onMapArgs = new object[2];
                }
                else handPassOnMap = null;
                FieldInfo drawingField = AccessTools.Field(handPass, "DrawHands");
                PropertyInfo drawProp = AccessTools.Property(handPass, "DrawHands");
                getPawn = BuildGetter<Pawn>(AccessTools.Field(handPass, "Pawn"));
                getDrawHands = BuildBoolGetter(drawProp != null ? drawProp.GetGetMethod(true) : (drawingField != null && drawingField.FieldType == typeof(bool) ? null : null));
                getCenter = BuildGetter<Vector3>(AccessTools.Field(handPass, "<Center>k__BackingField"));
                setSideView = BuildSetter<bool>(AccessTools.Field(handPass, "<SideView>k__BackingField"));
                positionsField = AccessTools.Field(handPass, "positions");
                axesField = AccessTools.Field(handPass, "axes");
                presentField = AccessTools.Field(handPass, "present");
                anchorsField = AccessTools.Field(handPass, "anchors");
                flippedField = AccessTools.Field(handPass, "flipped");

                bool membersOk = begin != null && finish != null && canDraw != null && getPawn != null && getDrawHands != null
                    && getCenter != null && setSideView != null && positionsField != null && axesField != null
                    && presentField != null && anchorsField != null && flippedField != null;
                if (!membersOk)
                {
                    Log.Message("[GNH 丝线×羞耻手部兼容] Seric 手部接口签名与本补丁不匹配，静默让路。");
                    return;
                }

                Harmony harmony = new Harmony(HarmonyId);
                harmony.Patch(begin, postfix: new HarmonyMethod(typeof(CoverHandRuntime), nameof(BeginPostfix)));
                harmony.Patch(finish, prefix: new HarmonyMethod(typeof(CoverHandRuntime), nameof(FinishPrefix)));
                harmony.Patch(canDraw, prefix: new HarmonyMethod(typeof(CoverHandRuntime), nameof(SdCoverCanDrawPrefix)));
                enabled = true;
                Log.Message("[GNH 丝线×羞耻手部兼容] 安装完成：遮挡状态将由 Seric 手部骨架/圆手贴图接管并播放遮挡摆动，羞耻与欲望原静态手节点让路。");
            }
            catch (Exception ex)
            {
                Fail("安装异常", ex);
            }
        }

        private static Func<object, T> BuildGetter<T>(FieldInfo field)
        {
            if (field == null) return null;
            ParameterExpression obj = Expression.Parameter(typeof(object), "o");
            Expression body = Expression.Field(Expression.Convert(obj, field.DeclaringType), field);
            return Expression.Lambda<Func<object, T>>(body, obj).Compile();
        }

        private static Action<object, T> BuildSetter<T>(FieldInfo field)
        {
            if (field == null) return null;
            ParameterExpression obj = Expression.Parameter(typeof(object), "o");
            ParameterExpression val = Expression.Parameter(typeof(T), "v");
            Expression body = Expression.Assign(Expression.Field(Expression.Convert(obj, field.DeclaringType), field), val);
            return Expression.Lambda<Action<object, T>>(body, obj, val).Compile();
        }

        private static Func<object, bool> BuildBoolGetter(MethodInfo getter)
        {
            if (getter == null || getter.ReturnType != typeof(bool)) return null;
            ParameterExpression obj = Expression.Parameter(typeof(object), "o");
            Expression call = Expression.Call(Expression.Convert(obj, getter.DeclaringType), getter);
            return Expression.Lambda<Func<object, bool>>(call, obj).Compile();
        }

        private static bool Near(float a, float b)
        {
            return Math.Abs(a - b) < 0.001f;
        }

        /// <summary>遮挡意图判据：开关、体模检测、SD_CoverBody 三档；最终是否真的绘制还受渲染 flags/模型等约束。</summary>
        private static bool TryGetCoverKind(Pawn pawn, out int kind, out float severity)
        {
            kind = -1;
            severity = 0f;
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null) return false;
            ExposureSettings settings = ExposureMod.Settings;
            if (settings == null || !settings.showHands) return false;
            if (!InfoHelper.SAActive && !InfoHelper.rimNudeActive) return false;
            Hediff cover = pawn.health.hediffSet.GetFirstHediffOfDef(DefDatabase<HediffDef>.GetNamedSilentFail("SD_CoverBody"));
            if (cover == null) return false;
            float sev = cover.Severity;
            if (Near(sev, CoverBody.hediffTwoHand)) { kind = 2; severity = sev; return true; }
            if (Near(sev, CoverBody.hediffOneHandBottom)) { kind = 0; severity = sev; return true; }
            if (Near(sev, CoverBody.hediffOneHandTop)) { kind = 1; severity = sev; return true; }
            return false;
        }

        /// <summary>Seric Begin 完成后：只标记本帧可接管，不改它的正常姿态；真正的坐标覆盖在 Finish 前进行。</summary>
        public static void BeginPostfix(object __instance, PawnDrawParms p)
        {
            takeoverPawn = null;
            if (!enabled || __instance == null) return;
            try
            {
                Pawn pawn = getPawn(__instance);
                if (pawn == null || !getDrawHands(__instance)) return;
                if (!TryGetCoverKind(pawn, out int kind, out float sev)) return;
                bool[] present = (bool[])presentField.GetValue(__instance);
                int have = (present[0] ? 1 : 0) + (present[1] ? 1 : 0);
                if ((kind == 2 && have < 2) || (kind != 2 && have < 1)) return;
                takeoverPawn = pawn;
                takeoverFrame = Time.frameCount;
                takeoverKind = kind;
                takeoverSeverity = sev;
                takeoverFacing = p.facing.AsInt;
                if (!firstTakeoverLogged)
                {
                    firstTakeoverLogged = true;
                    Log.Message("[GNH 丝线×羞耻手部兼容] 首次动画接管生效：pawn=" + pawn.LabelShort + "，档位=" + takeoverKind + "（0下体/1胸口/2双手），severity=" + sev.ToString("0.###") + "，朝向=" + takeoverFacing + "；本帧起由 Seric 手部动画执行遮挡，S&D 静态手节点让路。");
                }
            }
            catch (Exception ex)
            {
                Fail("遮挡接管判定异常", ex);
            }
        }

        /// <summary>S&amp;D 原静态手节点：仅当同一帧同一 Pawn 已由 Seric 成功接管时让路，其它情况完全不干预。</summary>
        public static bool SdCoverCanDrawPrefix(PawnRenderNode node, PawnDrawParms parms)
        {
            if (!enabled || node == null || node.tree == null || parms.Portrait || parms.DrawNow || parms.Statue || parms.Cache
                || parms.dead || parms.swimming || parms.bed != null || (((int)parms.flags & 0x304) != 0))
                return true;
            // 复刻 Seric HandHooks 的站立/爬行与发育阶段门槛：这些情况下它不画手，必须把静态手留给 S&D。
            if (parms.posture != PawnPosture.Standing && !parms.crawling) return true;
            try
            {
                Pawn pawn = node.tree.pawn;
                if (pawn == null || pawn.DevelopmentalStage.Baby() || pawn.DevelopmentalStage.Newborn()) return true;
                if (!TryGetCoverKind(pawn, out int kind, out _)) return true;
                // 独立判定 Seric 是否处于会画手的场景与镜头档位：其 CanDrawNow 在 PreDraw 阶段先于 Begin 求值，
                // 不能用本帧 Begin 才写入的标记；这里用 Seric 自己的 HandPass.OnMap（含已启用/在场/镜头）。
                if (handPassOnMap == null || onMapArgs == null) return true;
                lock (onMapArgs)
                {
                    onMapArgs[0] = pawn;
                    onMapArgs[1] = onMapZoomArg;
                    if (!(bool)handPassOnMap.Invoke(null, onMapArgs)) return true;
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// 遮挡手层级：正面86、侧面85、背向(朝北)回到身体后层 −4。
        /// 背面若用正面86会整只圆手压在背上，不符合“只从剪影边缘露一点指尖”的观感；
        /// 因此在北向把下体手放到身后并把中心略向下移（见 ApplyCoverPose），只让下缘少量露出，胸口手北向不画。
        /// </summary>
        private static float CoverAltitude(int facing)
        {
            if (facing == 0) return PawnRenderUtility.AltitudeForLayer(-4f);
            return PawnRenderUtility.AltitudeForLayer((facing == 1 || facing == 3) ? 85f : 86f);
        }

        /// <summary>Seric Finish 前：把它的原手数组临时改为遮挡目标；原 Finish 用同一套材质/骨架外观绘制。</summary>
        public static bool FinishPrefix(object __instance)
        {
            if (!enabled || __instance == null || takeoverPawn == null || takeoverFrame != Time.frameCount) return true;
            try
            {
                Pawn pawn = getPawn(__instance);
                if (!ReferenceEquals(pawn, takeoverPawn)) return true;
                ApplyCoverPose(__instance, pawn);
            }
            catch (Exception ex)
            {
                Fail("遮挡姿态应用异常", ex);
            }
            return true;
        }

        private static void ApplyCoverPose(object instance, Pawn pawn)
        {
            bool[] present = (bool[])presentField.GetValue(instance);
            Vector3[] positions = (Vector3[])positionsField.GetValue(instance);
            Vector2[] axes = (Vector2[])axesField.GetValue(instance);
            Thing[] anchors = (Thing[])anchorsField.GetValue(instance);
            bool[] flipped = (bool[])flippedField.GetValue(instance);
            Vector3 center = getCenter(instance);
            bool orig0 = present[0];
            bool orig1 = present[1];
            int lower = -1;
            int upper = -1;
            if (takeoverKind == 2) { lower = 0; upper = 1; }
            else if (takeoverKind == 0) lower = orig0 ? 0 : 1;
            else upper = orig1 ? 1 : 0;
            // S&D 胸口手在朝北时不显示；不能把 upper 在 present 中置真后交给 Seric 用普通坐标凭空画出来。
            if (upper >= 0 && takeoverFacing == 0) upper = -1;
            present[0] = lower == 0 || upper == 0;
            present[1] = lower == 1 || upper == 1;
            // 侧身时 Seric 本来只画主手；遮挡模式统一允许两手各司其职。
            setSideView(instance, false);

            bool sized = InfoHelper.SAActive;
            bool rimNude = InfoHelper.rimNudeActive;
            bool penis = Bodies.HasPenis(pawn);
            string body = pawn.story?.bodyType?.defName;
            float t = Time.time;
            float altitude = CoverAltitude(takeoverFacing);
            // 胸口手使用 S&D 真正消费的乳房发育严重度选桶；下体手用 CoverBody 档位本身不受影响。
            float breastSeverity = 0f;
            System.Collections.Generic.List<Hediff> breasts = rjw.PawnExtensions.GetBreastList(pawn);
            if (breasts != null)
            {
                for (int i = 0; i < breasts.Count; i++)
                    if (breasts[i] != null) breastSeverity = breasts[i].Severity;
            }
            if (lower >= 0)
            {
                ValueTuple<float, float> off = HandOffsets.Get(sized, rimNude, penis, body, takeoverFacing, takeoverSeverity, false);
                // 下体遮挡：一只手覆护并缓慢左右摩挲，带轻微呼吸位移。
                float dx = Mathf.Sin(t * 2.15f) * 0.016f + Mathf.Sin(t * 0.83f) * 0.006f;
                float dz = Mathf.Sin(t * 1.47f + 0.6f) * 0.010f;
                if (takeoverFacing == 0)
                {
                    // 背身：手在身体后层，中心朝下体剪影外下缘移约 0.055 格；身体遮住大部分，只露出下缘一小弧指尖。
                    // 幅度减半且以缓慢摩挲为主，看起来像指尖从臀下/私处边缘轻轻露出，而不是整只圆手贴在背后。
                    dx *= 0.45f;
                    dz = dz * 0.55f - 0.055f;
                }
                positions[lower] = center + new Vector3(off.Item1 + dx, altitude, off.Item2 + dz);
                float tilt = Mathf.Sin(t * 1.72f) * 0.10f;
                axes[lower] = new Vector2(Mathf.Cos(tilt), Mathf.Sin(tilt));
                anchors[lower] = null;
                flipped[lower] = false;
            }
            if (upper >= 0)
            {
                ValueTuple<float, float> off = HandOffsets.Get(sized, rimNude, penis, body, takeoverFacing, breastSeverity, true);
                // 胸口遮挡：第二只手轻覆胸口，慢呼吸式起伏；双手档与下手错频避免机械同步。
                float dx = Mathf.Sin(t * 1.57f + 1.1f) * 0.012f;
                float dz = Mathf.Sin(t * 2.30f) * 0.008f + Mathf.Sin(t * 0.78f + 0.4f) * 0.005f;
                positions[upper] = center + new Vector3(off.Item1 + dx, altitude, off.Item2 + dz);
                float tilt = Mathf.Sin(t * 1.33f + 0.7f) * 0.085f;
                axes[upper] = new Vector2(Mathf.Cos(tilt), Mathf.Sin(tilt));
                anchors[upper] = null;
                flipped[upper] = false;
            }
        }

        private static void Fail(string stage, Exception ex)
        {
            takeoverPawn = null;
            enabled = false;
            if (failedOnce) return;
            failedOnce = true;
            lock (Sync)
            {
                Log.Warning("[GNH 丝线×羞耻手部兼容] " + stage + "，已自动退回两个模组的原始渲染：" + ex);
            }
        }
    }
}
