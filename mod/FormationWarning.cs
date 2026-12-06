using Il2CppEmber.Simulation.Core.State.Effects.Conditions;
using ClassRef = Il2Cppgg.leyline.balancing.Data.BalancingRef<Il2CppEmber.Balancing.Sheets.Characters.Classes.IHeroClassEntry>;
using System;
using System.Collections.Generic;
using Il2CppEmber.Scopes.Battle.Board.Controllers;
using Il2CppEmber.Scopes.GameRun.UI.Slots.HeroPanel;
using Il2CppEmber.Scopes.GameRun.GameRegistry.Data.Characters;
using Il2CppEmber.Scopes.GameRun.Utilities.Tooltips;
using Il2CppEmber.Scopes.Application.UI.Tooltips;
using Il2CppEmber.Balancing.Sheets.Abilities.PassiveAbilities;
using Il2CppEmber.Balancing.Sheets.RankModifiers;
using Il2CppEmber.Simulation.Core.Utilities;
using Il2CppEmber.Balancing.SimulationBridge.Effects;
using Il2CppEmber.Simulation.Core.State.Effects.PlacementFeedbacks;
using Il2CppEmber.Scopes.Battle.UI;
using Il2CppEmber.Balancing.Sheets.Items;
using Il2CppEmber.Balancing.SimulationBridge.Effects.Actions;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Dillyrun;

public sealed partial class UtilityMod
{
    private BoardController formationBoard;
    private RectTransform formationSign;
    private GameRunTooltipController formationTooltips;
    private TooltipView formationProbe;
    private readonly List<RectTransform> formationTargets = new();
    private readonly List<(RectTransform Shaft, RectTransform Left, RectTransform Right)> formationLines = new();
    private IsEffectTargetInBackRowCondition backRowCheck;
    private IsEffectTargetInFrontRowCondition frontRowCheck;
    private IsEffectTargetOnlyAllyInBackTwoRowsCondition hermitCheck;
    private float nextFormationCheck;
    private int? formationHash;
    private float nextFormationRefresh;
    private bool readingFormationCheck, failedFormationCheck;
    private static readonly Color warningRed = new Color(1,.19f,.16f);

    private static void ReadItemCheck(TooltipView __instance, ConditionalBonusData __0)
    {
        var mod = instance;
        if (mod != null && mod.readingFormationCheck && mod.formationProbe == __instance)
            mod.failedFormationCheck |= !__0.IsConditionMet;
    }

    private static RectTransform WarningStroke(Transform parent)
    {
        var image = CreateRect("Formation warning line", parent).AddComponent<Image>();
        image.raycastTarget = false;
        image.color = warningRed;
        return image.rectTransform;
    }

    private static void PlaceStroke(RectTransform line, Vector2 from, Vector2 to, float width)
    {
        Vector2 delta = to - from;
        line.localPosition = (from + to) * .5f;
        line.sizeDelta = new Vector2(delta.magnitude, width);
        line.localRotation = Quaternion.Euler(0,0,Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg);
    }

    private RectTransform formationIcon;
    private bool fragmentFxAttached;
    private float nextFragmentLookup;

    private void AttachFragmentWarning(Button fight)
    {
        if (fragmentFxAttached || Time.unscaledTime < nextFragmentLookup) return;
        nextFragmentLookup = Time.unscaledTime + 2;
        var fragment = Object.FindObjectOfType<Il2CppEmber.Scopes.GameRun.Shop.UI.Views.KeyFragmentButtonView>(true);
        if (!fragment || !fragment.PayButton || fragment.BigVfx == null) return;
        var sourceButton = fragment.PayButton.GetComponent<RectTransform>();
        var fightRect = fight.GetComponent<RectTransform>();
        foreach (var source in fragment.BigVfx)
        {
            if (!source || source == fragment.gameObject || fragment.PayButton.transform.IsChildOf(source.transform)) continue;
            // Stretch-anchored fragment graphics need the button-sized parent they had in the shop.
            var clone = Object.Instantiate(source, formationSign, false);
            var rect = clone.GetComponent<RectTransform>();
            var original = source.GetComponent<RectTransform>();
            if (rect && original && sourceButton.rect.width > 0 && sourceButton.rect.height > 0)
            {
                var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
                original.GetWorldCorners(corners);
                var lower = sourceButton.InverseTransformPoint(corners[0]);
                var upper = sourceButton.InverseTransformPoint(corners[2]);
                rect.anchorMin = new Vector2((lower.x-sourceButton.rect.xMin)/sourceButton.rect.width,
                    (lower.y-sourceButton.rect.yMin)/sourceButton.rect.height);
                rect.anchorMax = new Vector2((upper.x-sourceButton.rect.xMin)/sourceButton.rect.width,
                    (upper.y-sourceButton.rect.yMin)/sourceButton.rect.height);
                rect.localScale = Vector3.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            else
            {
                var offset = sourceButton.InverseTransformPoint(source.transform.position);
                clone.transform.position = fightRect.TransformPoint(fightRect.rect.center + (Vector2)offset - sourceButton.rect.center);
            }
            clone.transform.SetAsFirstSibling();
            foreach (var graphic in clone.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            var fade = clone.GetComponent<CanvasGroup>() ?? clone.AddComponent<CanvasGroup>();
            fade.alpha *= .25f;
            fade.blocksRaycasts = false;
            foreach (var particles in clone.GetComponentsInChildren<ParticleSystem>(true))
            {
                var emission = particles.emission;
                emission.rateOverTimeMultiplier *= .35f;
                emission.rateOverDistanceMultiplier *= .35f;
            }
            clone.SetActive(true);
            fragmentFxAttached = true;
        }
    }

    private string lastSealReading;
    private bool SealNeedsTransfer(HeroData holder)
    {


        var classes = holder.Classes;
        var reader = formationTooltips.Context?.BattleContextReader;
        if (classes == null || reader == null) return false;
        int count = classes.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<ClassRef>>().Count;
        int limit = formationBoard._runSessionService._difficultyService._singleton.ChallengeWinsPerClass;
        bool matched = false;
        bool canProgress = false;
        string reading = holder.HeroRef.Id.ToString();
        for (int i = 0; i < count; i++)
        {
            var classRef = classes[i];
            if (classRef is null) continue;
            var entry = Il2CppEmber.Balancing.BalancingExtensions.ToEntry(classRef)
                .Cast<Il2CppEmber.Balancing.Sheets.Characters.Classes.HeroClassEntry>();
            string key = SealChargeKey(entry.Title) ?? SealChargeKey(entry.TagName);
            reading += $" {entry.Title}/{entry.TagName}";
            if (key == null) continue;
            matched = true;
            int charges = reader.GetGlobalCustomData(key).AsInt;
            reading += $" {charges}/{limit}";
            canProgress |= charges < limit;
        }
        if (reading != lastSealReading)
        {
            LoggerInstance.Msg($"Rift Seal holder and quest counts: {reading}");
            lastSealReading = reading;
        }
        return matched && !canProgress;
    }

    private static string SealChargeKey(string className)
    {
        return className?.Trim().ToLowerInvariant() switch
        {
            "tank" or "vanguard" => Il2CppEmber.Balancing.Utilities.CustomDataConstants.RiftAnchorTankVanguardCount,
            "assassin" or "duelist" or "warrior" => Il2CppEmber.Balancing.Utilities.CustomDataConstants.RiftAnchorAssassinDuelistWarriorCount,
            "mage" or "mystic" => Il2CppEmber.Balancing.Utilities.CustomDataConstants.RiftAnchorMageMysticCount,
            _ => null
        };
    }

    private readonly Dictionary<int, HeroId> equipmentBarOwners = new();

    private static void EquipmentBarBound(Il2CppEmber.Scopes.Battle.UI.Hud.HealthBarView __instance, HeroId __0)
    {
        if (instance != null) instance.equipmentBarOwners[__instance.GetInstanceID()] = __0;
    }

    private static void EquipmentBarDestroyed(Il2CppEmber.Scopes.Battle.UI.Hud.HealthBarView __instance)
    {
        instance?.equipmentBarOwners.Remove(__instance.GetInstanceID());
    }

    private bool SealSlotNeedsTransfer(HeroData holder)
    {
        try
        {
            return SealNeedsTransfer(holder);
        }
        catch (Exception error)
        {
            var detail = error.ToString();
            if (detail != lastSealError) LoggerInstance.Warning($"Rift Seal eligibility check failed: {detail}");
            lastSealError = detail;
        }
        return false;
    }

    private string lastSealError;

    private bool IsFormationSeal(ItemEntry entry)
    {
        if (formationBoard._anchorItemRef is not null && entry.Id.Equals(formationBoard._anchorItemRef.Id)) return true;
        string name = (entry.Title ?? "").Replace(" ", "").Replace("_", "");
        return name.Equals("RiftSeal", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("RiftAnchor", StringComparison.OrdinalIgnoreCase);
    }

    private readonly List<CanvasGroup> formationPulses = new();

    private void ClearFormationPulses()
    {
        foreach (var pulse in formationPulses)
            if (pulse) { pulse.gameObject.SetActive(false); Object.Destroy(pulse.gameObject); }
        formationPulses.Clear();
    }

    private void BuildFormationPulses()
    {
        ClearFormationPulses();
        foreach (var target in formationTargets)
        {
            var root = CreateRect("Formation pulse",target).GetComponent<RectTransform>();
            Stretch(root);
            var group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            formationPulses.Add(group);
            var size = target.rect.size * .5f + Vector2.one * 2;
            var a = new Vector2(-size.x,-size.y);
            var b = new Vector2(size.x,-size.y);
            PlaceStroke(WarningStroke(root),a,b,1.6f);
            PlaceStroke(WarningStroke(root),b,-a,1.6f);
            PlaceStroke(WarningStroke(root),-a,-b,1.6f);
            PlaceStroke(WarningStroke(root),-b,a,1.6f);
        }
    }

    private void CheckFormation()
    {
        if (!formationBoard) formationBoard = Object.FindObjectOfType<BoardController>();
        if (!formationBoard) { ClearFormationPulses(); return; }
        var button = formationBoard._startBattleButton;
        if (playing || !button || !button.isActiveAndEnabled ||
            formationBoard._runSessionDataReader.BattleFlowState.CurrentValue != Il2CppEmber.Scopes.GameRun.RunSession.Data.BattleFlowState.Placement)
        {
            ClearFormationPulses();
            if (formationSign) formationSign.gameObject.SetActive(false);
            formationHash = null;
            return;
        }
        if (!formationSign)
        {
            fragmentFxAttached = false;
            formationLines.Clear();
            formationHash = null;
            formationSign = CreateRect("Formation warning", button.transform).GetComponent<RectTransform>();
            Stretch(formationSign);
            formationIcon = CreateRect("Warning icon", formationSign).GetComponent<RectTransform>();
            formationIcon.anchorMin = formationIcon.anchorMax = new Vector2(0,.5f);
            formationIcon.anchoredPosition = new Vector2(39,0);
            var a = new Vector2(-15,-12);
            var b = new Vector2(15,-12);
            var c = new Vector2(0,15);
            PlaceStroke(WarningStroke(formationIcon),a,b,3.5f);
            PlaceStroke(WarningStroke(formationIcon),b,c,3.5f);
            PlaceStroke(WarningStroke(formationIcon),c,a,3.5f);
            PlaceStroke(WarningStroke(formationIcon),new Vector2(0,7), new Vector2(0,-3),3);
            PlaceStroke(WarningStroke(formationIcon),new Vector2(-1.5f,-7),new Vector2(1.5f,-7),3);
        }
        if (!formationTooltips) formationTooltips = Object.FindObjectOfType<GameRunTooltipController>(true);
        if (!formationTooltips) return;
        bool refresh = formationHash == null || Time.unscaledTime >= nextFormationRefresh;
        if (refresh)
        {
            foreach (var slot in Object.FindObjectsOfType<BottomHeroView>())
            {
                if (!slot.isActiveAndEnabled || slot.IsEmpty || slot.IsReserveSlot) continue;
                var owner = slot._HeroId_k__BackingField;
                if (owner?.HasValue == true) partyBindings[slot.GetInstanceID()] = (slot, owner.Value);
            }
            nextFormationRefresh = Time.unscaledTime + 1f;
        }
        var heroes = new List<(BottomHeroView Slot, Vector2Int Cell, HeroData Holder)>();

        var hash = new HashCode();
        var candidates = new List<(Il2CppEmber.Scopes.GameRun.UI.Slots.PlaceholderSlotView Slot, RectTransform Target, bool Seal)>();
        if (!combatHud) combatHud = Object.FindObjectOfType<BattleUIController>();
        foreach (var pair in partyBindings.Values)
        {
            var slot = pair.Slot;
            if (!slot || !slot.isActiveAndEnabled || slot.IsReserveSlot || slot.IsEmpty ||
                slot._gameRegistryReader == null || !slot._gameRegistryReader.TryGetHeroData(pair.Id,out var data) || data == null) continue;
            var holder = data.Cast<HeroData>();
            var cell = holder.CellPosition;
            heroes.Add((slot,cell,holder));

            hash.Add(pair.Id.GetHashCode()); hash.Add(cell); hash.Add(slot.GetInstanceID());
            foreach (var ability in slot._abilitiesView._abilities)
                if (ability && ability._abilityIcon && ability._abilityIcon.sprite) hash.Add(ability._abilityIcon.sprite.GetInstanceID());
        }
        // Placement bars can be pre-spawned before their simulation entity IDs are registered.
        // The visible field slots already own the same item tooltip the player can inspect.
        if (combatHud && combatHud._healthBarsParentTransform)
        foreach (var fieldBar in combatHud._healthBarsParentTransform.GetComponentsInChildren<Il2CppEmber.Scopes.Battle.UI.Hud.HealthBarView>())
        {
            if (!equipmentBarOwners.TryGetValue(fieldBar.GetInstanceID(), out var owner)) continue;
            var registry = combatHud._gameRegistryReader;
            if (registry == null || !registry.TryGetHeroData(owner, out var ownerData) || ownerData == null ||
                registry.IsHeroInReserve(owner)) continue;
            var slots = fieldBar._itemSlotViews;
            if (slots == null) continue;
            foreach (var fieldSlot in slots)
            {
                if (!fieldSlot || !fieldSlot._activeSlotParent || !fieldSlot._activeSlotImage || !fieldSlot._activeSlotParent.activeInHierarchy) continue;
                var source = fieldSlot._itemTooltipSource;
                var entry = source?._itemEntry?.TryCast<ItemEntry>();
                if (entry == null) continue;
                bool seal = IsFormationSeal(entry);
                if (seal)
                {
                    if (!SealSlotNeedsTransfer(ownerData.Cast<HeroData>())) continue;
                }
                else
                {
                    string title = (entry.Title ?? "").Replace(" ", "").Replace("'", "").Replace("’", "").Replace("_", "");
                    bool positional = title.Contains("WizardsFocus",StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("DeadeyeHood",StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("SentinelsPlate",StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("LoneWolfsBow",StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("SquiresHelm",StringComparison.OrdinalIgnoreCase) ||
                        title.Contains("SquiresSword",StringComparison.OrdinalIgnoreCase);
                    if (!positional)
                    {
                        foreach (var effect in entry.GetAllEffects())
                            if (effect?.TryCast<ModularEffectWithPlacementFeedback>()?.PlacementFeedback != null) positional = true;
                    }
                    if (!positional || (entry.HasQuestEffect && !source._effectsReader.IsQuestEffectCompleted(fieldSlot.ItemId.Value))) continue;
                }
                var target = fieldSlot._activeSlotImage.rectTransform;
                hash.Add(target.GetInstanceID()); hash.Add(entry.Pointer); hash.Add(seal);
                candidates.Add((fieldSlot,target,seal));
            }
        }
        int signature = hash.ToHashCode();
        if (refresh || formationHash != signature)
        {
            if (!formationTooltips) formationTooltips = Object.FindObjectOfType<GameRunTooltipController>(true);
            if (!formationTooltips || !formationTooltips._tooltipView) return;
            if (!formationProbe)
            {
                formationProbe = Object.Instantiate(formationTooltips._tooltipView,formationBoard.transform);
                formationProbe.gameObject.SetActive(false);
            }
            var previousTargets = formationTargets.ToArray();
            formationTargets.Clear();
            foreach (var hero in heroes)
            {
                int adjacent = 0;
                bool allyBehind = false;
                bool allyInFront = false;
                foreach (var other in heroes)
                {
                    if (other.Slot == hero.Slot || HexGridUtils.Distance(other.Cell,hero.Cell) != 1) continue;
                    adjacent++;
                    allyBehind |= HexGridUtils.IsCellBehind(other.Cell,hero.Cell);
                    allyInFront |= HexGridUtils.IsCellInFront(other.Cell,hero.Cell);
                }
                foreach (var ability in hero.Slot._abilitiesView._abilities)
                {
                    if (!ability || !ability.gameObject.activeInHierarchy) continue;
                    var source = ability._abilityTooltipSource;
                    var passive = source?._passiveAbilityEntry?.TryCast<PassiveAbilityEntry>();
                    var modifier = source?._rankModifierEntry?.TryCast<RankModifierEntry>();
                    bool isLover = passive?.Title?.Contains("Lover", StringComparison.OrdinalIgnoreCase) == true;
                    bool needsBehind = false;
                    bool needsInFront = false;
                    bool needsOneNeighbor = modifier?.Title?.Replace(" ","").Contains("ScalingAttack",StringComparison.OrdinalIgnoreCase) == true;
                    string name = (modifier?.Title ?? "").Replace(" ", "").Replace("_", "");
                    bool backRow = name.Contains("FromTheShadows", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("RearSupport", StringComparison.OrdinalIgnoreCase);
                    bool frontRow = name.Contains("CriticalDefenses", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("MageArmor", StringComparison.OrdinalIgnoreCase);
                    bool aloneAtBack = name.Contains("Hermit", StringComparison.OrdinalIgnoreCase);
                    var effects = passive?.GetAllEffects() ?? modifier?.GetAllEffects();
                    if (effects != null)
                    {
                        foreach (var effect in effects)
                        {
                            var feedback = effect?.TryCast<ModularEffectWithPlacementFeedback>()?.PlacementFeedback;
                            if (feedback == null) continue;
                            backRow |= feedback.TryCast<IsInBackRow>() != null;
                            frontRow |= feedback.TryCast<IsInFrontRow>() != null;
                            aloneAtBack |= feedback.TryCast<OnlyHeroBackTwoRows>() != null;
                            needsOneNeighbor |= feedback.TryCast<AdjacentToExactlyOne>() != null;
                            needsInFront |= feedback.TryCast<ExactlyOneAllyInFront>() != null ||
                                feedback.TryCast<ExactlyOneAllyInFrontAndSelf>() != null;
                            needsBehind |= feedback.TryCast<ExactlyOneAllyBehind>() != null ||
                                feedback.TryCast<ExactlyOneAllyBehindAndSelf>() != null ||
                                feedback.TryCast<ExactlyOneAllyBehindSelfOnly>() != null;
                        }
                    }
                    if (isLover && !needsBehind && !needsInFront)
                    {
                        var wearer = hero.Holder.HeroEntry.Cast<Il2CppEmber.Balancing.Sheets.Characters.Heroes.HeroEntry>();
                        needsInFront = string.Equals(wearer.Title, "Sal", StringComparison.OrdinalIgnoreCase);
                        needsBehind = !needsInFront;
                    }
                    bool failedRow = false;
                    if ((backRow || frontRow || aloneAtBack) && formationTooltips.Context?.BattleContextReader is { } reader)
                    {
                        var owner = hero.Holder.EntityId;
                        if (backRow)
                            failedRow |= !(backRowCheck ??= new()).IsTargetConditionMet(default, reader, null, owner);
                        if (frontRow)
                            failedRow |= !(frontRowCheck ??= new()).IsTargetConditionMet(default, reader, null, owner);
                        if (aloneAtBack)
                            failedRow |= !(hermitCheck ??= new()).IsTargetConditionMet(default, reader, null, owner);
                    }
                    if (failedRow || (needsInFront && !allyInFront) || (needsBehind && !allyBehind) || (needsOneNeighbor && adjacent != 1))
                        formationTargets.Add(ability._abilityIcon.rectTransform);
                }
            }
            foreach (var candidate in candidates)
            {
                if (candidate.Seal) { formationTargets.Add(candidate.Target); continue; }
                var source = candidate.Slot._itemTooltipSource;
                formationProbe.Clear();
                source.Context = formationTooltips.Context;
                failedFormationCheck = false;
                readingFormationCheck = true;
                try { source.PopulateView(formationProbe, formationTooltips._tooltipConfig, formationTooltips._keywordParser); }
                finally { readingFormationCheck = false; }
                if (failedFormationCheck) formationTargets.Add(candidate.Target);
            }
            if (formationHash == null || !System.Linq.Enumerable.SequenceEqual(previousTargets, formationTargets))
                BuildFormationPulses();
            formationHash = signature;
        }
        formationSign.gameObject.SetActive(formationTargets.Count > 0);
        if (formationTargets.Count == 0) return;
        AttachFragmentWarning(button);
        var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        bool hover = Mouse.current != null && RectTransformUtility.RectangleContainsScreenPoint(
            button.GetComponent<RectTransform>(), Mouse.current.position.ReadValue(),camera);
        for (int i=0; i<Math.Max(formationTargets.Count,formationLines.Count); i++)
        {
            if (i == formationLines.Count) formationLines.Add((WarningStroke(formationIcon), WarningStroke(formationIcon), WarningStroke(formationIcon)));
            var line = formationLines[i];
            bool show = hover && i < formationTargets.Count && formationTargets[i] && formationTargets[i].gameObject.activeInHierarchy;
            line.Shaft.gameObject.SetActive(show);
            line.Left.gameObject.SetActive(show);
            line.Right.gameObject.SetActive(show);
            if (show)
            {
                var target = formationTargets[i];
                var targetCanvas = target.GetComponentInParent<Canvas>().rootCanvas;
                var targetCamera = targetCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : targetCanvas.worldCamera;
                var screen = RectTransformUtility.WorldToScreenPoint(targetCamera, target.TransformPoint(target.rect.center));
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(formationIcon, screen, camera, out var center)) continue;
                var direction = center.normalized;
                var tip = center - direction * 8;
                var wing = new Vector2(-direction.y, direction.x) * 5;
                var tail = tip - direction * 11;
                PlaceStroke(line.Shaft,direction * 17,tip,2.5f);
                PlaceStroke(line.Left,tail + wing,tip,3);
                PlaceStroke(line.Right,tail - wing,tip,3);
            }
        }
    }

    private void UpdateFormationWarning()
    {
        float pulseAlpha = .36f + .14f * Mathf.Sin(Time.unscaledTime * 3.2f);
        foreach (var pulse in formationPulses) if (pulse) pulse.alpha = pulseAlpha;
        if (Time.unscaledTime < nextFormationCheck) return;
        nextFormationCheck = Time.unscaledTime + (formationBoard ? .12f : 1f);
        try { CheckFormation(); }
        catch (Exception error)
        {
            ClearFormationPulses();
            if (formationSign) formationSign.gameObject.SetActive(false);
            formationHash = null;
            nextFormationCheck = Time.unscaledTime + 3;
            LoggerInstance.Warning($"Formation warning unavailable: {error}");
        }
    }
}
