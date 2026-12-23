using System;
using System.Text;
using Mdl.Ui;
using UnityEngine;
using UnityEngine.UI;

namespace DreamlightVR;

// The active effects list on the watch, fitted to the page. The game's list (BuffTip) sizes itself in
// WaitThenAdjustSize: when its entries are taller than GetMaxTooltipHeight (from the nearest "SafeArea" above it, our
// holder) it switches to scrolling (NeedsScrollingVertical: its entries moved into its scroll view, sized for the
// flat HUD's corner). So the holder is made tall (BuffRoom), the list never needs to scroll and shows all its
// entries at once; the holder is then scaled down so the list (BuffDetailList) fits the page. Each time the number
// of effects changes, the list's parts are written to the log (count, rects, scale, alpha, scrolling, mask).
internal static partial class Watch
{
	private const float BuffRoom = 3000f;
	private static int buffCountLogged = -1;
	private static float buffCountAt;

	private static void FitBuffs()
	{
		if (!pieces.TryGetValue("buffs", out Piece p) || p.T == null || p.T.WasCollected)
		{
			return;
		}
		Transform list = p.T.Find("BuffDetailList");
		RectTransform lr = list != null ? list.GetComponent<RectTransform>() : null;
		if (lr == null)
		{
			return;
		}
		if (PagesOnScreen)
		{
			// on the armband the page is fitted with the others (FitPage)
			return;
		}
		float h = lr.rect.height * Mathf.Abs(lr.lossyScale.y / Mathf.Max(1e-9f, buffHolder.lossyScale.y));
		float fit = h > 1f ? Mathf.Min(1f, PageWidth * 0.82f / h) : 1f;
		float now = buffHolder.localScale.x;
		if (Mathf.Abs(now - fit) > 0.01f)
		{
			buffHolder.localScale = new Vector3(fit, fit, 1f);
		}
		RecordBuffs(p.T, lr, fit);
	}

	private static void RecordBuffs(RectTransform tip, RectTransform list, float fit)
	{
		BuffTip bt = tip.GetComponent<BuffTip>();
		if (bt == null)
		{
			return;
		}
		int n = 0;
		try
		{
			n = bt._buffItems != null ? bt._buffItems.Count : -1;
		}
		catch
		{
		}
		if (n == buffCountLogged)
		{
			buffCountAt = Time.unscaledTime;
			return;
		}
		// half a second after the count changed: the game has laid it out by then
		if (Time.unscaledTime - buffCountAt < 0.5f)
		{
			return;
		}
		buffCountLogged = n;
		var s = new StringBuilder("Watch: effects list with " + n + " effect(s): page scale " + fit.ToString("F2"));
		try
		{
			CanvasGroup cg = bt._canvasGroup;
			s.Append(", alpha ").Append(cg != null ? cg.alpha.ToString("F2") : "?");
			s.Append(", scrolling ").Append(bt.NeedsScrollingVertical()).Append(" (max height ").Append(bt.GetMaxTooltipHeight().ToString("F0")).Append(')');
			s.Append(", tip ").Append(Rect(tip)).Append(", list ").Append(Rect(list));
			s.Append(", container ").Append(Rect(bt._buffContainer)).Append(" under ").Append(bt._buffContainer != null && bt._buffContainer.parent != null ? bt._buffContainer.parent.name : "?");
			s.Append(", background ").Append(Rect(bt._buffBg));
			ScrollRect sr = bt._buffTipScrollRect;
			if (sr != null)
			{
				s.Append(", scroll view ").Append(sr.gameObject.activeInHierarchy ? "on" : "off").Append(" viewport ").Append(Rect(sr.viewport))
					.Append(" content ").Append(Rect(sr.content));
			}
			foreach (Mask m in tip.GetComponentsInChildren<Mask>(true))
			{
				s.Append(", mask ").Append(m.name).Append(' ').Append(Rect(m.rectTransform)).Append(m.isActiveAndEnabled ? " on" : " off");
			}
			foreach (RectMask2D m in tip.GetComponentsInChildren<RectMask2D>(true))
			{
				s.Append(", rect mask ").Append(m.name).Append(' ').Append(Rect(m.rectTransform)).Append(m.isActiveAndEnabled ? " on" : " off");
			}
		}
		catch (Exception ex)
		{
			s.Append(" (").Append(ex.Message).Append(')');
		}
		Plugin.L.LogInfo(s.ToString());
	}

	// a rect in the pages' space: its middle and size
	private static string Rect(RectTransform r)
	{
		if (r == null || r.WasCollected || pagesRoot == null)
		{
			return "none";
		}
		Rect rect = r.rect;
		Vector3 a = pagesRoot.InverseTransformPoint(r.TransformPoint(rect.min)), b = pagesRoot.InverseTransformPoint(r.TransformPoint(rect.max));
		return "(" + ((a.x + b.x) * 0.5f).ToString("F0") + ", " + ((a.y + b.y) * 0.5f).ToString("F0") + " size " + Mathf.Abs(b.x - a.x).ToString("F0") + " x " + Mathf.Abs(b.y - a.y).ToString("F0") + (r.gameObject.activeInHierarchy ? "" : " hidden") + ")";
	}
}
