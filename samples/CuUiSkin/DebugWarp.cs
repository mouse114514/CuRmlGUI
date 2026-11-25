using System;
using BepInEx.Logging;
using UnityEngine;

namespace CuUiSkin
{
    /// <summary>
    /// 开发期快捷键（和 F9 的 UI 诊断放一起）：
    /// <list type="bullet">
    /// <item><b>F8</b>：把玩家瞬移到**本层底部**，直接触发 SaveMenu（省掉 15 分钟跑图）；</item>
    /// <item><b>F7</b>：把玩家瞬移到**本层顶部**（回地面）。</item>
    /// </list>
    /// 触发条件照抄原版 <c>WorldGeneration.Update</c>：普通层要 <c>y &lt; -halfHeight + 3.1</c>，
    /// 第 10 层（最深处）要 <c>y &gt; halfHeight - 5</c>。
    /// </summary>
    public sealed class DebugWarp : MonoBehaviour
    {
        public ManualLogSource Log;

        private const KeyCode WarpBottomKey = KeyCode.F8;
        private const KeyCode WarpTopKey = KeyCode.F7;

        private void Update()
        {
            if (Input.GetKeyDown(WarpBottomKey)) Warp(toBottom: true);
            else if (Input.GetKeyDown(WarpTopKey)) Warp(toBottom: false);
        }

        private void Warp(bool toBottom)
        {
            try
            {
                var world = global::WorldGeneration.world;
                var pc = global::PlayerCamera.main;
                if (world == null || pc == null || pc.body == null)
                {
                    Log?.LogWarning("[CuRmlGUI] warp: 场景里还没有世界/玩家");
                    return;
                }

                var body = pc.body;
                float half = world.halfHeight;
                Vector3 p = body.transform.position;

                // 普通层底部是 -halfHeight + 3.1 之外；第 10 层是最深处，判定反过来（y > halfHeight - 5）。
                // 第 10 层用 half - 4（> half - 5，留 1px 余量）；原代码 half-6 / half-5.5 都
                // 低于阈值，F8/F7 都不弹 SaveMenu。
                float y;
                if (toBottom)
                    y = world.biomeDepth == 10 ? half - 4f : -half + 2f;
                else
                    y = world.biomeDepth == 10 ? half - 4f : half - 20f;

                var target = new Vector3(p.x, y, p.z);

                // 位置与刚体一起改，避免下一帧被物理拉回去。
                body.transform.position = target;
                if (body.rb != null)
                {
                    body.rb.position = new Vector2(target.x, target.y);
                    body.rb.velocity = Vector2.zero;
                    body.rb.angularVelocity = 0f;
                }
                Log?.LogInfo("[CuRmlGUI] warp -> " + (toBottom ? "bottom" : "top") +
                             " depth=" + world.biomeDepth + " half=" + half +
                             " y=" + y.ToString("0.0"));
            }
            catch (Exception e)
            {
                Log?.LogError("[CuRmlGUI] warp failed: " + e);
            }
        }
    }
}
