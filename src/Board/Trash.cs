using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using FistVR;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// Deleting: TRASH MODE (trigger deletes the pointed item), the bin, and CLEAR TABLE. What is deleted is remembered in the
	/// DELETED tab (Deleted.cs, DeletedPanel.cs).
	/// </summary>
	public partial class Board
	{
		// ---------- trash mode and the bin ----------

		private void ToggleTrashMode()
		{
			_trashMode = !_trashMode;
			if (_trashButton != null) _trashButton.Lit = _trashMode;
			if (_trashFx != null) _trashFx.SetActive(_trashMode);
			Flash(_trashMode ? L("TRASH MODE: trigger on an item deletes it" + (PointerAlways ? "" : " (point with B / Y held, or reach it)"), "TRASH MODE：アイテムにトリガーで削除" + (PointerAlways ? "" : "（B / Y で指すか、手を寄せる）")) : L("Trash mode off", "TRASH MODE 解除"));
		}

		/// <summary>
		/// Trash mode look (calm but clear): a thin red line around the grid, the button red, red on the pointed item. Up to a47 all
		/// frames, the table's edge and its turntable were red too, and the grid's edge glowed (too loud, the user).
		/// </summary>
		private void BuildTrashEffects(float sx, float syTop, float syBot)
		{
			_trashFx = new GameObject("TrashModeEffects");
			_trashFx.transform.SetParent(transform, false);
			{
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				float g = 0.003f * _ui;
				Color red = Seen(new Color(0.72f, 0.22f, 0.17f, 1f));
				AddQuad(v, c, t, -sx, syTop - g, sx, syTop, red, red, red, red);
				AddQuad(v, c, t, -sx, syBot, sx, syBot + g, red, red, red, red);
				AddQuad(v, c, t, -sx, syBot + g, -sx + g, syTop - g, red, red, red, red);
				AddQuad(v, c, t, sx - g, syBot + g, sx, syTop - g, red, red, red, red);
				Mesh m = Own(new Mesh());
				ApplyMesh(m, v, c, t);
				GameObject go = new GameObject("RedEdge");
				go.transform.SetParent(_trashFx.transform, false);
				go.transform.localPosition = new Vector3(0f, 0f, -0.002f);
				go.AddComponent<MeshFilter>().sharedMesh = m;
				MeshRenderer r = go.AddComponent<MeshRenderer>();
				r.sharedMaterial = _matVignette;
				r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
				r.receiveShadows = false;
			}
			_trashFx.SetActive(false);
			_trashHover = new GameObject("TrashTarget");
			_trashHover.transform.SetParent(transform, false);
			_trashHoverMesh = Own(new Mesh());
			_trashHover.AddComponent<MeshFilter>().sharedMesh = _trashHoverMesh;
			MeshRenderer hr = _trashHover.AddComponent<MeshRenderer>();
			hr.sharedMaterial = _matTrashOutline;
			hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			hr.receiveShadows = false;
			_trashHover.SetActive(false);
		}

		/// <summary>Trash mode: red outline (and faint red fill) on the item the pointer is on.</summary>
		private void UpdateTrashHover()
		{
			if (_trashHover == null) return;
			StashEntry e = _modal == ModalKind.None && _tooltipEntry != null && _tooltipFrame >= Time.frameCount - 1 && _slots.ContainsKey(_tooltipEntry.Id) ? _tooltipEntry : null;
			if (e == null)
			{
				if (_trashHover.activeSelf) _trashHover.SetActive(false);
				return;
			}
			Vector2 c = FootprintCenter(e.X, e.Y, e.W, e.H);
			_trashHover.transform.localPosition = new Vector3(c.x, c.y, -0.0025f);
			if (_trashHoverW != e.W || _trashHoverH != e.H || _trashHoverRed != _trashMode)
			{
				_trashHoverW = e.W;
				_trashHoverH = e.H;
				_trashHoverRed = _trashMode;
				List<Vector3> v = new List<Vector3>();
				List<Color> cl = new List<Color>();
				List<int> t = new List<int>();
				Color a = _pal.Accent;
				// a lighter card: a black gun stands out on it, and its texts still do
				Color fill = _trashMode ? Seen(new Color(0.62f, 0.13f, 0.09f, 0.30f)) : Shine(Color.Lerp(a, Color.white, 0.8f), HoverBright, 1f, 0.10f);
				Color line = Seen(_trashMode ? new Color(0.88f, 0.26f, 0.19f, 1f) : Color.Lerp(new Color(a.r, a.g, a.b, 1f), Color.white, 0.35f));
				AddRoundRect(v, cl, t, Vector2.zero, e.W * _cs - _cs * 0.06f, e.H * _cs - _cs * 0.06f, CardRadius, fill, fill, true, Mathf.Min(_cs * 0.035f, 0.006f), line);
				ApplyMesh(_trashHoverMesh, v, cl, t);
			}
			if (!_trashHover.activeSelf) _trashHover.SetActive(true);
		}

		/// <summary>Trash mode: delete one stored item (its data and the shown copy).</summary>
		private void DeleteEntry(StashEntry e)
		{
			if (e == null || !Page.Entries.Contains(e) || DeletedFileBroken()) return;
			Board other = HolderElsewhere(e);
			Displayed d;
			if (other != null)
			{
				if (other._displayed.TryGetValue(e.Id, out d) && InHand(d)) return; // taken from there at this moment
				other.LetGo(e); // read back and removed there
				other.RemoveSlot(e);
			}
			if (_displayed.TryGetValue(e.Id, out d)) ReadBeforeDelete(d);
			List<DeletedItem> gone = new List<DeletedItem>();
			Remember(e, DeletedBy.TrashMode, gone);
			bool kept = AddDeleted(gone);
			if (d != null)
			{
				_displayed.Remove(e.Id);
				if (d.Obj != null)
				{
					_displayedByObj.Remove(d.Obj);
					UnregisterParts(d.Obj);
					RemoveItemPointables(d);
					ReleaseHandsFrom(d.Obj);
					DestroyShown(d.Obj);
				}
			}
			_missingParts.Remove(e.Id);
			Page.Entries.Remove(e);
			RemoveSlot(e);
			SaveSoon();
			StashBoardPlugin.Log.LogInfo("Trash: deleted " + e.DisplayName + " (" + e.ItemID + ") from " + Group.Name + " page " + (_pageIndex + 1) + ".");
			Flash(L("Deleted " + NameOf(e), NameOf(e) + " を削除しました") + KeptNote(kept));
		}

		/// <summary>An item let go over the bin.</summary>
		private void TrashObject(FVRPhysicalObject o)
		{
			if (DeletedFileBroken()) return; // it falls
			string name = NameOf(o);
			List<DeletedItem> gone = new List<DeletedItem>();
			DeletedItem it = RememberLoose(o, DeletedBy.Bin);
			if (it != null) gone.Add(it);
			bool kept = AddDeleted(gone);
			StashBoardPlugin.Log.LogInfo("Trash: deleted " + name + " (dropped on the bin).");
			DestroyShown(o); // a bag: with what is in it
			Flash(L("Deleted " + name, name + " を削除しました") + KeptNote(kept));
		}

		/// <summary>
		/// The hand (board local lp) is at the trash bin: over it (or up to 3 cm past its edges), at most 15 cm in front of it or
		/// 10 cm behind its face. Only the hand counts, not the size of what it holds.
		/// </summary>
		private bool HandAtBin(Vector3 lp)
		{
			if (!_panelOpen || IsMini) return false;
			float m = 0.03f / Mathf.Max(0.01f, _scale);
			float z = lp.z * _scale;
			return Mathf.Abs(lp.x - _binCenter.x) < _binSize.x / 2f + m && Mathf.Abs(lp.y - _binCenter.y) < _binSize.y / 2f + m
				&& z > -0.15f && z < 0.10f;
		}

		// ---------- CLEAR TABLE ----------

		/// <summary>CLEAR TABLE: the first press asks (the button turns red for a few seconds), the second deletes.</summary>
		private void PressClearTable()
		{
			if (_table == null)
			{
				Flash(L("This set has no table", "このセットにはテーブルがありません"));
				return;
			}
			if (Time.unscaledTime > _clearTableAskUntil)
			{
				_clearTableAskUntil = Time.unscaledTime + 3f;
				SetClearTableAsk(true);
				Flash(L("Press CLEAR TABLE again to delete what lies on the table", "もう一度 CLEAR TABLE を押すと、テーブルの上の物を削除します"));
				return;
			}
			SetClearTableAsk(false);
			ClearTable();
		}

		private void SetClearTableAsk(bool ask)
		{
			if (!ask) _clearTableAskUntil = -1f;
			if (_clearTableButton == null) return;
			_clearTableButton.Lit = ask;
			if (_clearTableButton.Label != null) _clearTableButton.Label.text = ask ? "PRESS AGAIN" : ClearTableLabel;
		}

		/// <summary>Deletes the loose items lying on this board's table (not the vise's platform, not what sits on it).</summary>
		private void ClearTable()
		{
			if (DeletedFileBroken()) return;
			ItemsOnTable();
			List<FVRPhysicalObject> objs = new List<FVRPhysicalObject>();
			foreach (Rigidbody rb in _tableRiders)
			{
				FVRPhysicalObject o = rb != null ? rb.GetComponent<FVRPhysicalObject>() : null;
				if (o != null && !IsViseThing(o)) objs.Add(o);
			}
			_tableRiders.Clear();
			bool kept = AddDeleted(RememberTable(objs)); // all of them before any goes
			List<string> names = new List<string>();
			foreach (FVRPhysicalObject o in objs)
			{
				if (names.Count < 12) names.Add(o.ObjectWrapper != null ? o.ObjectWrapper.DisplayName : o.name);
				DestroyShown(o); // a bag: with what is in it
			}
			int n = objs.Count;
			if (n == 0)
			{
				Flash(L("Nothing on the table", "テーブルの上には何もありません"));
				return;
			}
			StashBoardPlugin.Log.LogInfo("Clear table: deleted " + n + " item(s): " + string.Join(", ", names.ToArray()) + (n > names.Count ? ", ..." : "") + ".");
			Flash(L("Deleted " + n + " item(s) from the table", "テーブルの上の " + n + " 個を削除しました") + KeptNote(kept));
		}
	}
}
