using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HolyScreenSaver.Data;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace HolyScreenSaver.HudHandler
{
    public class HudHandler
    {
        private readonly IGameGui gameGui;
        public CharacterStats characterstats;
        public List<Dictionary<string, string>> categories;
        private List<ActiveHudElement> ActiveHudElements;
        public readonly Random _rng = new();

        public HudHandler(IGameGui gameGui)
        {
            this.gameGui = gameGui;
            this.characterstats = new CharacterStats();
            this.categories = new List<Dictionary<string, string>>
            {
                HudIdentifiers.Hotbars,
                HudIdentifiers.Combat,
                HudIdentifiers.World,
            };
            this.ActiveHudElements = new List<ActiveHudElement>();
        }

        public void Dispose()
        {
            this.ActiveHudElements.Clear();
            this.categories.Clear();
        }

        public void addActiveHudElement(ActiveHudElement element)
        {
            this.ActiveHudElements.Add(element);
        }

        public void clearActiveHudElements()
        {
            this.ActiveHudElements.Clear();
        }

        public unsafe nint GetAddonPtr(string hudElementName)
        {
            var addonPtrWrapper = this.gameGui.GetAddonByName(hudElementName, 1);
            return (nint)addonPtrWrapper;
        }

        public unsafe Vector2? getHotbarPosition(nint addonPtr)
        {
            if (addonPtr == nint.Zero)
                return null;

            var addon = (AtkUnitBase*)addonPtr;
            return new Vector2(addon->X, addon->Y);
        }

        public ActiveHudElement? getActiveHudElement(string elementId)
        {
            return this.ActiveHudElements.Find(e => e.ElementId == elementId);
        }

        public unsafe void SetHotbarPosition(ActiveHudElement element, Vector2 newPos)
        {
            var addon = (AtkUnitBase*)element.AddonPtr;
            if (addon == null)
                return;

            addon->X = (short)newPos.X;
            addon->Y = (short)newPos.Y;

            if (addon->RootNode != null)
            {
                addon->RootNode->X = newPos.X;
                addon->RootNode->Y = newPos.Y;
                addon->RootNode->IsDirty = true;
            }
        }

        public unsafe Vector2 GetElementScaledSize(ActiveHudElement element)
        {
            if (element == null)
                return Vector2.Zero;

            var addon = (AtkUnitBase*)element.AddonPtr;
            if (addon == null)
                return Vector2.Zero;

            if (addon->RootNode != null)
            {
                float scale = addon->Scale > 0.01f ? addon->Scale : 1f;
                float width = addon->RootNode->Width * scale;
                float height = addon->RootNode->Height * scale;
                return new Vector2(width, height);
            }

            return new Vector2(addon->GetScaledWidth(true), addon->GetScaledHeight(true));
        }

        public Vector2 GetViewPortSize()
        {
            var size = ImGui.GetMainViewport().Size;
            return size.X > 0 && size.Y > 0 ? size : new Vector2(1920f, 1080f);
        }

        public unsafe void UpdateElementPosition(ActiveHudElement element)
        {
            if (element == null)
                return;

            Vector2 nextPos = element.CurrentPosition + element.Velocity;
            element.CurrentPosition = nextPos;
            SetHotbarPosition(element, nextPos);
        }

        public unsafe void HandleBouncing(ActiveHudElement element)
        {
            if (element == null)
                return;

            var addon = (AtkUnitBase*)element.AddonPtr;
            if (addon == null)
                return;

            Vector2 screen = GetViewPortSize();
            Vector2 size = GetElementScaledSize(element);

            float maxX = Math.Max(1f, screen.X - size.X);
            float maxY = Math.Max(1f, screen.Y - size.Y);

            float vx = element.Velocity.X;
            float vy = element.Velocity.Y;
            float px = element.CurrentPosition.X;
            float py = element.CurrentPosition.Y;
            bool bounced = false;

            if (px <= 0f)
            {
                vx = Math.Abs(vx);
                px = 0f;
                bounced = true;
            }
            else if (size.X < screen.X && px + size.X >= screen.X)
            {
                vx = -Math.Abs(vx);
                bounced = true;
            }

            if (py <= 0f)
            {
                vy = Math.Abs(vy);
                py = 0f;
                bounced = true;
            }
            else if (size.Y < screen.Y && py + size.Y >= screen.Y)
            {
                vy = -Math.Abs(vy);
                bounced = true;
            }

            if (bounced)
            {
                HandleSize(element);

                // Recalculate size after scaling so right/bottom edge uses the new size
                Vector2 newSize = GetElementScaledSize(element);
                float newMaxX = Math.Max(1f, screen.X - newSize.X);
                float newMaxY = Math.Max(1f, screen.Y - newSize.Y);

                if (vx < 0f && px + newSize.X > screen.X)
                    px = newMaxX;

                if (vy < 0f && py + newSize.Y > screen.Y)
                    py = newMaxY;

                element.Velocity = new Vector2(vx, vy);
                element.CurrentPosition = new Vector2(px, py);
                SetHotbarPosition(element, element.CurrentPosition);
            }
        }

        public unsafe void HandleSize(ActiveHudElement element)
        {
            if (element == null)
                return;

            var addon = (AtkUnitBase*)element.AddonPtr;
            if (addon == null)
                return;

            float currentScale = addon->Scale > 0.01f ? addon->Scale : 1f;
            float targetScale = (float)(_rng.NextDouble() * 1.0 + 0.65); // 0.65x to 1.65x

            // Move 45% toward the new target on each bounce for a smoother transition
            float nextScale = Math.Clamp(currentScale + (targetScale - currentScale) * 0.45f, 0.65f, 1.65f);

            addon->Scale = nextScale;

            if (addon->RootNode != null)
            {
                addon->RootNode->ScaleX = nextScale;
                addon->RootNode->ScaleY = nextScale;
                addon->RootNode->IsDirty = true;
            }
        }
    }
}
