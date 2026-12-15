using System;
using System.Collections.Concurrent;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace LocalAIChat
{
    public class SubModule : MBSubModuleBase
    {
        // HTTP replies arrive on a background thread, and touching game UI from there crashes,
        // so replies are queued and handled on the game thread's next tick.
        private static readonly ConcurrentQueue<Action> GameThreadWork = new ConcurrentQueue<Action>();

        public static void RunOnGameThread(Action action) => GameThreadWork.Enqueue(action);

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            ModSettings.Load();
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            InformationManager.DisplayMessage(new InformationMessage(
                "[Local AI Chat] loaded. Endpoint: " + ModSettings.Endpoint, new Color(0.5f, 0.8f, 1f)));
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter starter)
            {
                starter.AddBehavior(new FreeConversationBehavior());
            }
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            while (GameThreadWork.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        "[Local AI Chat] " + e.Message, new Color(1f, 0.3f, 0.3f)));
                }
            }
        }
    }
}
