using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace DMS_Legion.AXF12
{
    /// <summary>
    /// 延迟到下一帧（或下一 GUI 帧）执行的 Action 队列。用于多点轰炸等在 Targeter 结束后再启动下一轮选点，
    /// 避免在 actionWhenFinished 调用链内直接 BeginTargeting 导致选点器被覆盖。
    /// 队列仅归属当前游戏，GameComponentUpdate 与 GameComponentOnGUI 均可推进，以便暂停状态下 UI 仍能推进。
    /// </summary>
    public class AXF12DeferredActionComponent : GameComponent
    {
        private readonly Game game;
        private readonly Queue<Action> pending = new Queue<Action>();
        private int lastProcessedFrame = -1;

        public AXF12DeferredActionComponent(Game game)
        {
            this.game = game;
        }

        public static void Enqueue(Action action)
        {
            if (action == null)
            {
                return;
            }

            EnsureInstance()?.pending.Enqueue(action);
        }

        private static AXF12DeferredActionComponent? EnsureInstance()
        {
            Game? game = Current.Game;
            if (game == null)
            {
                return null;
            }

            AXF12DeferredActionComponent? component = game.GetComponent<AXF12DeferredActionComponent>();
            if (component == null)
            {
                component = new AXF12DeferredActionComponent(game);
                game.components.Add(component);
            }

            return component;
        }

        public override void GameComponentUpdate()
        {
            DrainQueue();
        }

        public override void GameComponentOnGUI()
        {
            DrainQueue();
        }

        /// <summary>每 Unity 帧最多执行队列中一项，避免 Update 与 OnGUI 同帧重复排空。</summary>
        private void DrainQueue()
        {
            if (!ReferenceEquals(game, Current.Game))
            {
                // 旧游戏的组件即使仍收到回调，也不能执行或继续保留旧选点委托。
                pending.Clear();
                return;
            }

            int frame = Time.frameCount;
            if (frame == lastProcessedFrame)
            {
                return;
            }

            lastProcessedFrame = frame;
            if (pending.Count > 0)
            {
                pending.Dequeue()?.Invoke();
            }
        }
    }
}
