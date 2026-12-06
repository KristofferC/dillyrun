using System;
using System.Collections.Generic;
using Il2CppEmber.Scopes.GameRun.Shop.UI;
using Il2CppTMPro;
using UnityEngine;
using Il2CppEmber.Scopes.Application.UI.Tooltips;
using Il2CppEmber.Scopes.Application.UI.Tooltips.Sources;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace Dillyrun;

public sealed partial class UtilityMod
{
    // A miss branch consumes the selected rank's banked weight for the remaining slots.
    private static double PityChance(double[] weights, double[] bases, int target, int slots)
    {
        double total = 0;
        foreach (double w in weights) total += w;
        if (slots <= 0 || total <= 0 || weights[target] <= 0) return 0;
        double chance = weights[target] / total;
        if (slots == 1) return chance;
        for (int i = 0; i < weights.Length; i++)
        {
            double w = weights[i];
            if (i == target || w <= 0) continue;
            weights[i] = Math.Max(0, bases[i]);
            chance += w / total * PityChance(weights, bases, target, slots - 1);
            weights[i] = w;
        }
        return chance;
    }

    private static Texture2D pityGradient;
    private static Texture2D goldPityGradient;
    private static Texture2D GetPityGradient(bool eligible)
    {
        ref Texture2D gradient = ref (eligible ? ref goldPityGradient : ref pityGradient);
        if (gradient) return gradient;
        gradient = new Texture2D(2, 1, TextureFormat.RGBA32, false);
        gradient.wrapMode = TextureWrapMode.Clamp;
        gradient.filterMode = FilterMode.Bilinear;
        gradient.SetPixel(0, 0, eligible ? new Color(.33f,.20f,.045f) : new Color(.10f,.20f,.19f));
        gradient.SetPixel(1, 0, eligible ? new Color(.72f,.50f,.10f) : new Color(.16f,.40f,.32f));
        gradient.Apply(false, true);
        return gradient;
    }

    private Image pityHoverBar;
    private GameObject pityHint;

    private void UpdatePityHover()
    {
        if (!pityHoverBar || !pityHint || !pityHoverBar.isActiveAndEnabled) return;
        var canvas = pityHoverBar.canvas.rootCanvas;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        bool over = mouse != null && RectTransformUtility.RectangleContainsScreenPoint(
            pityHoverBar.rectTransform, mouse.position.ReadValue(), camera);
        if (pityHint.activeSelf != over) pityHint.SetActive(over);
    }

    private void DrawPity(ShopUIController shop)
    {
        var session = shop._shopService._runSessionReader;
        var table = shop._shopService._shopSingleton;
        int act = session.CurrentActIndex;

        var baseWeights = table.GetHeroRankChancesForChunk(session.CurrentChunkIndex);
        var increments = table.GetHeroRankChanceIncreasesForChunk(session.CurrentChunkIndex);
        var bank = shop._shopReader.Data.ManipulationData.HeroRankChanceIncreases;
        // Rank keys come from the active table, whose first key is C.
        var ranks = new List<int>();
        for (int key = 0; key <= 8; key++) if (baseWeights.ContainsKey(key)) ranks.Add(key);

        int target = ranks.FindIndex(key => baseWeights[key].AsFloat < 0 &&
            increments.TryGetValue(key, out var increase) && increase.AsFloat > 0);
        if (target != 2 && target != 3)
        {
            LoggerInstance.Msg($"Pity lane unavailable in act index {act}, chunk {session.CurrentChunkIndex}. Rank keys: {string.Join(",", ranks)}.");
            return;
        }
        var step = increments[ranks[target]];
        var bases = new double[ranks.Count];
        var weights = new double[ranks.Count];
        double bonus = 0;
        for (int i = 0; i < ranks.Count; i++)
        {
            bases[i] = baseWeights[ranks[i]].AsFloat;
            double saved = bank.TryGetValue(ranks[i], out var increase) ? increase.AsFloat : 0;
            weights[i] = Math.Max(0, bases[i] + saved);
            if (i == target) bonus = saved;
        }
        int missesToUnlock = (int)Math.Floor(-bases[target] / step.AsFloat) + 1;
        int misses = (int)Math.Round(bonus / step.AsFloat);
        bool eligible = weights[target] > 0;
        double fill = eligible ? PityChance(weights, bases, target, table.HeroChoicesPerShop) : (double)misses / missesToUnlock;
        string value = eligible ? $"{fill:P1}" : $"{misses}/{missesToUnlock}";
        var proceed = shop._proceedButton.GetComponent<RectTransform>();
        var template = shop._proceedButton.GetComponentInChildren<TextMeshProUGUI>(true);
        var board = proceed.parent;
        while (board.parent && !shop._heroChoicesPanel.transform.IsChildOf(board)) board = board.parent;
        var root = Mark("Hero pity", board);
        root.pivot = new Vector2(1,.5f);
        root.position = proceed.TransformPoint(new Vector3(proceed.rect.xMin - 80, proceed.rect.center.y, 0));
        root.sizeDelta = new Vector2(214,48);
        var face = root.gameObject.AddComponent<Image>();
        root.gameObject.layer = proceed.gameObject.layer;
        face.raycastTarget = true;
        face.color = eligible ? new Color(1f,.82f,.39f) : new Color(.43f,.43f,.37f);
        var track = CreateRect("Pity track", root).AddComponent<Image>();
        Stretch(track.rectTransform);
        var inset = Vector2.one * (eligible ? 2f : 1f);
        track.rectTransform.offsetMin = inset;
        track.rectTransform.offsetMax = -inset;
        track.color = new Color(.09f,.12f,.12f);
        track.raycastTarget = false;
        var bar = CreateRect("Pity fill", track.transform).AddComponent<RawImage>();
        Stretch(bar.rectTransform);
        bar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01((float)fill),1);
        bar.texture = GetPityGradient(eligible);
        bar.uvRect = new Rect(.25f, 0, .5f, 1);
        bar.raycastTarget = false;
        var label = CreateLabel(root, template, 18);
        Stretch(label.rectTransform);
        label.rectTransform.offsetMax = new Vector2(-27,0);
        label.alignment = TextAlignmentOptions.Center;
        label.text = value + "   >>>";
        var cards = shop._heroChoicesPanel._heroCardShopItemViews;
        var sprites = cards[0]._heroCardView._rankNameSprites;
        var rank = CreateRect("Target rank", root).AddComponent<Image>();
        rank.rectTransform.anchorMin = rank.rectTransform.anchorMax = new Vector2(1,.5f);
        rank.rectTransform.anchoredPosition = new Vector2(-21,0);
        rank.rectTransform.sizeDelta = new Vector2(25,28);
        rank.sprite = sprites[target];
        rank.preserveAspect = true;
        rank.raycastTarget = false;
        string tier = target == 2 ? "A" : "S";
        pityHoverBar = face;
        var hint = CreateRect("Pity tooltip", root).AddComponent<Image>();
        pityHint = hint.gameObject;
        hint.raycastTarget = false;
        hint.color = new Color(.10f,.13f,.14f,.99f);
        var native = UnityEngine.Object.FindObjectOfType<TooltipView>(true);
        var skin = native ? native.GetComponent<Image>() : null;
        if (!skin && native) skin = native.GetComponentInChildren<Image>(true);
        if (skin)
        {
            hint.sprite = skin.sprite;
            hint.type = skin.type;
            hint.material = skin.material;
            hint.color = skin.color;
        }
        var rect = hint.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f,0);
        rect.pivot = new Vector2(.5f,1);
        rect.anchoredPosition = new Vector2(0,-6);
        rect.sizeDelta = new Vector2(320,108);
        var labelHint = CreateLabel(rect, template, 16);
        Stretch(labelHint.rectTransform);
        labelHint.margin = new Vector4(12,7,12,7);
        labelHint.alignment = TextAlignmentOptions.MidlineLeft;
        labelHint.text = $"Each fresh regular shop or reroll without rank {tier} builds pity. After {missesToUnlock} misses, the next fresh roll can offer {tier}. Seeing {tier} resets pity. Frozen offers add no pity. The percentage is the chance of seeing {tier} on the next fresh roll.";
        pityHint.SetActive(false);
        LoggerInstance.Msg($"Shop pity displayed: rank {tier}, {value} (act index {act}, chunk {session.CurrentChunkIndex}).");
    }
}


