using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The language of the explanations (OPTIONS > GENERAL > LANGUAGE): the settings' help texts, the line at the bottom of the
	/// OPTIONS window, the hints of the board's buttons and the messages on the top display. Names of buttons and settings stay
	/// English, and so does the log.
	/// AUTO follows the PC's language. Japanese text is drawn with the PC's own Japanese font (the board's font has none).
	/// </summary>
	public partial class Board
	{

		/// <summary>Explanations in Japanese (LANGUAGE = 日本語, or AUTO on a Japanese PC).</summary>
		public static bool Ja
		{
			get
			{
				int l = 0;
				try { l = StashBoardPlugin.Store.Data.Language; }
				catch (System.Exception) { }
				if (l == 1) return false;
				if (l == 2) return true;
				return Application.systemLanguage == SystemLanguage.Japanese;
			}
		}

		private static string L(string en, string ja)
		{
			return Ja ? ja : en;
		}

		// ---------- the board's button hints ----------

		private BoardButton _gearButton;
		private TextMesh _binHelp; // the small text on TRASH

		/// <summary>The hints of the board's own buttons, in the chosen language (again when it changes).</summary>
		private void ApplyHints()
		{
			if (_binHelp != null) _binHelp.text = L("drop here to delete", "ここで離すと削除");
			if (_gearButton != null) _gearButton.Hint = L("OPTIONS|sets (size, table, ammo), pointer, vise, bags, language, performance", "OPTIONS|セット（マス数・テーブル・弾）・ポインター・バイス・バッグ・言語・読み込み");
			if (_unloadTableButton != null) _unloadTableButton.Hint = L("UNLOAD TABLE|loose rounds on the table, and those in its magazines, go into this set (AMMO tab open: the set chosen there)", "UNLOAD TABLE|テーブルの上の弾と、マガジンの中の弾を、開いているセットにしまう（AMMO タブを開いているときは、そこで選んだセット）");
			if (_clearTableButton != null) _clearTableButton.Hint = L("CLEAR TABLE|deletes everything lying on the table (press twice; what is on the vise stays)", "CLEAR TABLE|テーブルに置いた物をすべて削除（2 回押す。バイスに載せた物は残る）");
			if (_panelButton != null) _panelButton.Hint = L("FOLD|hide or show the side panel", "FOLD|横のパネルを隠す / 出す");
			if (_resetButton != null) _resetButton.Hint = L("RESET TILT|stand the board upright again", "RESET TILT|ボードをまっすぐ立て直す");
			if (_lockButton != null)
				_lockButton.Hint = _controlsLocked
					? L("UNLOCK|let the board, its table and the vise be moved again", "UNLOCK|ボード・テーブル・バイスをまた動かせるようにする")
					: L("LOCK|keep the board, its table and the vise from being moved or turned", "LOCK|ボード・テーブル・バイスを動かしたり回したりできないようにする");
			if (_miniTabOn != null) _miniTabOn.Hint = L("SIDE|show another page here, small; use it like the board", "SIDE|別のページを小さく表示（ボードと同じように使える）");
			if (_miniTabAmmo != null) _miniTabAmmo.Hint = L("AMMO|the loose rounds of a set: take some out, or fill a magazine with them", "AMMO|セットにあるバラの弾を、取り出したり、マガジンに込めたりする");
			if (_ammoSetButton != null) _ammoSetButton.Hint = L("SET|its loose rounds are shown and used; rounds let go of in front of this tab go into it", "SET|ここで選んだセットの弾を数えて使う。このタブの前で離した弾も、ここに入る");
			if (_ammoCalButton != null) _ammoCalButton.Hint = L("CALIBER|choose which caliber is shown", "CALIBER|表示する口径を選ぶ");
			if (_ammoCycleButton != null)
				_ammoCycleButton.Hint = L("USE CYCLE|load the kinds below in turn, from the bottom row up (the top row is fired first)", "USE CYCLE|下の行から順番に込める（一番上の行から撃つ）");
			foreach (BoardButton b in _ammoCyc)
				if (b != null) b.Hint = L("CYCLE|choose the kind for this row (\u2014 = the row is skipped)", "CYCLE|この行の弾の種類を選ぶ（\u2014 の行は飛ばす）");
			for (int i = 0; i < _ammoLoad.Length; i++)
				if (_ammoLoad[i] != null)
					_ammoLoad[i].Hint = i == 0 ? L("FULL|fill what is in the slot", "FULL|スロットのマガジンを満タンにする") : L("LOAD|this much into what is in the slot", "LOAD|この数だけ、スロットのマガジンに込める");
			if (_ammoUnload != null) _ammoUnload.Hint = L("UNLOAD|take the rounds out of what is in the slot and put them back", "UNLOAD|スロットのマガジンの弾を抜いて、元の場所にしまう");
			if (_miniTabDel != null) _miniTabDel.Hint = L("DELETED|the last " + Deleted.Max + " items you deleted: grip one to take it back", "DELETED|削除したアイテム（新しい " + Deleted.Max + " 個まで）。グリップで手に取る");
			if (_delAllButton != null) _delAllButton.Hint = L("DELETE ALL|empty this list for good (press twice)", "DELETE ALL|このリストを完全に空にする（2 回押す）");
			if (_miniTabOff != null) _miniTabOff.Hint = L("OFF|show nothing here", "OFF|ここに何も表示しない");
		}

		/// <summary>The language changed: the hints, and the words on the cards that stay as they were written.</summary>
		private void ApplyLanguage()
		{
			ApplyHints();
			RefreshMbTexts();
			if (_pageRef == null) return;
			foreach (StashEntry e in _pageRef.Entries)
			{
				Slot s;
				if (RoundCount(e) > 0 && _slots.TryGetValue(e.Id, out s)) RefreshNameText(s, e); // "and 2 others"
			}
		}

		// ---------- OPTIONS > GENERAL > LANGUAGE ----------

		private void LanguageRow(float y)
		{
			int cur = 0;
			try { cur = Mathf.Clamp(StashBoardPlugin.Store.Data.Language, 0, 2); }
			catch (System.Exception) { }
			ChoiceRow("Language", y, new[] { "AUTO", "ENGLISH", "日本語" }, cur, 0, k =>
			{
				StashBoardPlugin.Store.Data.Language = k;
				SaveSoon();
				foreach (Board ob in All) if (ob != null && !ob._closing) ob.ApplyLanguage();
				ShowOptions(GeneralTab);
			});
		}
	}
}
