using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The language of the explanations (OPTIONS > UNIVERSAL OPTIONS > LANGUAGE): the (?) help texts, the line at the bottom of the
	/// OPTIONS window, the hints of the board's buttons and the messages on the top display. Names of buttons and settings stay
	/// English, and so does the log.
	/// AUTO follows the PC's language. Japanese text is drawn with the PC's own Japanese font (the board's font has none).
	/// </summary>
	public partial class Board
	{
		private const int LangTab = 7; // OPTIONS > UNIVERSAL OPTIONS > LANGUAGE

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

		private static string HelpFor(string key)
		{
			string help;
			if (!(Ja && RowHelpJa.TryGetValue(key, out help)) && !RowHelp.TryGetValue(key, out help)) return null;
			string d;
			if (RowDefault.TryGetValue(key, out d)) help += L("\nDefault: ", "\n初期値：") + d;
			return help;
		}

		/// <summary>The default of each setting, added to its (?) text (as the value is shown in the window).</summary>
		private static readonly Dictionary<string, string> RowDefault = new Dictionary<string, string>
		{
			{ "Columns", SetDefaults.Cols.ToString() },
			{ "Rows", SetDefaults.Rows.ToString() },
			{ "Board size", SetDefaults.ScalePercent + " %" },
			{ "Table", "ON" },
			{ "Length", "AUTO" },
			{ "Depth", SetDefaults.TableDepthCm + " cm" },
			{ "Height", -Mathf.RoundToInt(SetDefaults.TableDrop * 100f) + " cm" },
			{ "Table toward you", Mathf.RoundToInt(SetDefaults.TableForward * 100f) + " cm" },
			{ "Rounds per cell", "H3VR" },
			{ "Pointer", "HOLD B / Y" },
			{ "Vise", "ON" },
			{ "Left / right", "MIDDLE" },
			{ "Toward you", "ON EDGE" },
			{ "Language", "AUTO" },
			{ "Items at once", "8" },
			{ "Preload", "ON" },
			{ "Pages around", "1" },
			{ "Other sets", "ON" },
			{ "Around other sets", "0" },
			{ "Keep pages", "ON" },
			{ "How many", "3" },
			{ "Last page of each set", "ON" },
			{ "Use icons", "ON" },
			{ "Icons from", "150 MB" },
			{ "Modular as icons", "OFF" },
			{ "Stats panel", "OFF" },
			{ "MB on cards", "OFF" },
			{ "Detailed log", "OFF" },
			{ "Preset", "STANDARD" },
		};

		private static readonly Dictionary<string, string> RowHelpJa = new Dictionary<string, string>
		{
			// SET OPTIONS (セットごと)
			{ "Set", "変更するセットを選びます。\n名前が緑色 = いまボードに表示しているセット。" },
			{ "Columns", "横のマス数（4 - " + MaxCols + "）。APPLY で反映します。\n減らすときは、なくなるマスのアイテムを先に移動してください。" },
			{ "Rows", "縦のマス数（3 - " + MaxRows + "）。APPLY で反映します。\n減らすときは、なくなるマスのアイテムを先に移動してください。" },
			{ "Board size", "ボードとアイテムの大きさ（" + MinScale + " - " + MaxScale + " %、5 % 刻み）。\n100 % で1マス20 cm。APPLY で反映します。" },
			{ "Table", "アイテムを置けるテーブルをボードの下に出します。セットごとに別々です。" },
			{ "Length", "テーブルの長さ（10 cm 刻み）。\nAUTO（リセットボタン）= ボードと同じ長さ。" },
			{ "Depth", "テーブルの奥行き（手前方向、20 - 100 cm）。" },
			{ "Height", "ボードの下端からのテーブルの高さ（+ で高く）。\nテーブル手前の両角の下にある透明な箱でも変えられます。" },
			{ "Table toward you", "テーブルをボードからどれだけ手前に出すか。" },
			{ "Rounds per cell", "1マスに入る弾の数。\nH3VR：片手で持てる数まで。\nEFT LIKE：口径ごと（9x19 は100、5.56 は80、12ga は25 など）。\nALL " + AmmoStacks.MaxPerSlot + "：どの弾も" + AmmoStacks.MaxPerSlot + "発まで。\n取り出すと片手分が出て、残りはマスに残ります。" },
			// UNIVERSAL OPTIONS (全セット共通)
			{ "Pointer", "アイテムの指し方（全セット共通）。\nHOLD B / Y：B / Y を押している間だけ、ゲームのグラブレーザーで\n指せます（クラシック操作はタッチパッド押し込み）。ALWAYS：いつでも。\nボタンやハンドルは、どちらでも普段のポインターで使えます。\n指したアイテムは名前が出て、グリップで取れます。\n手前10 cm 以内に手を寄せても、グリップで取れます。" },
			{ "Vise", "テーブル手前の縁に付く、Modular Workshop のプラットフォームの台。\nリングの上で離すとはまり、つかむと外れます。\n手前の短いバーで回せます（左右90度まで）。全セット共通。\nボードを閉じるか OFF にすると、載せた物は保存され次に戻ります。" },
			{ "Left / right", "バイスの左右の位置。\n下の透明な円柱でも動かせます（真ん中でカチッと止まります）。" },
			{ "Toward you", "バイスを手前にどれだけ出すか（0 - 30 cm）。\nON EDGE（0 cm）= 中心がテーブルの手前の縁。\n横の小さなブロックでも動かせます。" },
			{ "Language", "(?) の説明、この窓の下の一行、ボタンの説明、上の表示の\nメッセージの言語。AUTO：PC の言語。\nボタンや設定の名前は英語のままです。" },
			// PERFORMANCE > LOADING
			{ "Items at once", "同時に読み込むアイテムの数（1 - 16）。\n多いほどページが早く埋まりますが、カクつきやすくなります。" },
			// PRELOAD
			{ "Preload", "近くのページを裏で読み込み、早く開けるようにします。\n読み込んだ分は、ゲームを再起動するまでメモリに残ります。\nPC の空きメモリが3 GB を切ると止まります。" },
			{ "Pages around", "今のページの前後、何ページまで先読みするか（0 - 10）。" },
			{ "Other sets", "ほかのセットを開いたときのページも先読みして、\nセットの切り替えを速くします。" },
			{ "Around other sets", "Other sets が ON のとき、そのページの前後\n何ページまで先読みするか（0 - 10）。" },
			// MEMORY
			{ "Keep pages", "離れたページを隠して残し、戻ったときにすぐ表示します。\n増えるメモリはわずかです。" },
			{ "How many", "残しておくページの数（1 - 20）。古いものから消えます。" },
			{ "Last page of each set", "Keep pages が ON のとき、セットを切り替えて離れたページも\n残します（How many の数には入りません）。" },
			// ICONS
			{ "Use icons", "重い（MB が大きい）アイテムを、押すまでアイテムスポナーの絵で\n表示します（Icons from 参照）。トリガーで読み込み、グリップで手に取ります。\n一度読み込んだ物は、ゲームを終えるまで実物のままです。" },
			{ "Icons from", "この MB 以上のアイテムをアイコンで表示します（0 = すべて）。\nアタッチメントも含めたアイテム全体で測ります。" },
			{ "Modular as icons", "Modular Workshop の銃は、MB に関係なく、\nトリガーかグリップを押すまでアイコンで表示します。" },
			// 下の段
			{ "Preset", "LOADING・PRELOAD・MEMORY・ICONS をまとめて設定します。\nLIGHT：メモリとカクつきを抑えます（同時4個、先読みなし、\n残すページ2、100 MB からアイコン、Modular の銃はアイコン）。\nSTANDARD：初期値です。\nFAST：ページが早く開く代わりにメモリを多く使います\n（同時16個、前後2ページ先読み、6ページ残す、300 MB からアイコン）。\nCUSTOM：自分で値を変えたときに光ります。" },
			// DEBUG
			{ "Stats panel", "メモリと読み込みの数値を、ボードの左のパネルに出します。" },
			{ "MB on cards", "各カードに、アイテムの MB（オレンジ = アイコン表示）と、\n読み込みで増えたメモリを出します。\nON の間は、ページを1つずつ読み込みます。" },
			{ "Detailed log", "ログに詳しい情報を書き出します。不具合の報告時に ON にしてください。" },
		};

		// ---------- the board's button hints ----------

		private BoardButton _gearButton;

		/// <summary>The hints of the board's own buttons, in the chosen language (again when it changes).</summary>
		private void ApplyHints()
		{
			if (_gearButton != null) _gearButton.Hint = L("OPTIONS|grid size, table, ammo, pointer, vise, sets, performance", "OPTIONS|マス数・テーブル・弾・ポインター・バイス・セット・パフォーマンスの設定");
			if (_unloadTableButton != null) _unloadTableButton.Hint = L("UNLOAD TABLE|loose rounds on the table, and those in its magazines, go into this set (AMMO tab open: the set chosen there)", "UNLOAD TABLE|テーブルの上の弾と、マガジンの中の弾を、開いているセットにしまう（AMMO タブを開いているときは、そこで選んだセット）");
			if (_clearTableButton != null) _clearTableButton.Hint = L("CLEAR TABLE|deletes everything lying on the table (press twice; what is on the vise stays)", "CLEAR TABLE|テーブルに置いた物をすべて削除（2回押す。バイスに載せた物は残る）");
			if (_panelButton != null) _panelButton.Hint = L("FOLD|hide or show the side panel", "FOLD|横のパネルを隠す / 出す");
			if (_resetButton != null) _resetButton.Hint = L("RESET TILT|stand the board upright again", "RESET TILT|ボードをまっすぐ立て直す");
			if (_lockButton != null)
				_lockButton.Hint = _controlsLocked
					? L("UNLOCK|let the board, its table and the vise be moved again", "UNLOCK|ボード・テーブル・バイスをまた動かせるようにする")
					: L("LOCK|keep the board, its table and the vise from being moved or turned", "LOCK|ボード・テーブル・バイスを動かしたり回したりできないようにする");
			if (_miniTabOn != null) _miniTabOn.Hint = L("SIDE PAGE|show another page here, small; use it like the board", "SIDE PAGE|別のページを小さく表示（ボードと同じように使える）");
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
			if (_miniTabDel != null) _miniTabDel.Hint = L("DELETED|the last " + Deleted.Max + " items you deleted: grip one to take it back", "DELETED|削除したアイテム（新しい " + Deleted.Max + " 個まで）。グリップで手に取る");
			if (_delAllButton != null) _delAllButton.Hint = L("DELETE ALL|empty this list for good (press twice)", "DELETE ALL|このリストを完全に空にする（2回押す）");
			if (_miniTabOff != null) _miniTabOff.Hint = L("OFF|show nothing here", "OFF|ここに何も表示しない");
		}

		// ---------- OPTIONS > UNIVERSAL OPTIONS > LANGUAGE ----------

		private void BuildLangTab(float w, float top)
		{
			float u = _ui;
			float lx = -w / 2f + 0.06f * u;
			float y = top;
			RowLabel("Language", lx, y, HelpX * u);
			int cur = 0;
			try { cur = Mathf.Clamp(StashBoardPlugin.Store.Data.Language, 0, 2); }
			catch (System.Exception) { }
			string[] names = { "AUTO", "ENGLISH", "日本語" };
			float bw = 0.13f * u;
			for (int k = 0; k < 3; k++)
			{
				int mk = k;
				BoardButton b = DialogButton(names[k], new Vector3((-0.06f + 0.14f * k) * u, y, -0.003f), new Vector2(bw, OptBtnH * u), () =>
				{
					StashBoardPlugin.Store.Data.Language = mk;
					SaveSoon();
					foreach (Board ob in All) if (ob != null && !ob._closing) ob.ApplyHints();
					ShowOptions(LangTab);
				}, false);
				b.Lit = cur == k;
			}
			_optMsg.text = L("All sets.", "全セット共通。");
		}
	}
}
