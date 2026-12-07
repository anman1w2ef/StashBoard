using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The (?) texts of the OPTIONS window's settings, in English and Japanese (LANGUAGE), with each setting's default and, for
	/// numbers, its range. Shown by HelpDot / UpdateHelp (Options.cs). A new setting gets a row in RowHelp, RowHelpJa and RowDefault
	/// (and RowRange for a number).
	/// </summary>
	public partial class Board
	{
		/// <summary>The (?) text of a setting: what it does, then its default and (numbers) its range.</summary>
		private static string HelpFor(string key)
		{
			string help;
			if (!(Ja && RowHelpJa.TryGetValue(key, out help)) && !RowHelp.TryGetValue(key, out help)) return null;
			string d;
			if (RowDefault.TryGetValue(key, out d)) help += L("\nDefault: ", "\n初期値：") + d;
			string[] r;
			if (RowRange.TryGetValue(key, out r)) help += L("\nRange: " + r[0] + " ~ " + r[1] + r[2], "\n範囲：" + r[0] + "～" + r[1] + r[2]);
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

		/// <summary>
		/// The smallest and largest value of each number setting (and its unit), added to its (?) text under the default. The same
		/// limits are written in the settings file's descriptions (Plugin.cs) and kept where the values are changed and used.
		/// </summary>
		private static readonly Dictionary<string, string[]> RowRange = new Dictionary<string, string[]>
		{
			{ "Columns", new[] { "4", MaxCols.ToString(), "" } },
			{ "Rows", new[] { "3", MaxRows.ToString(), "" } },
			{ "Board size", new[] { MinScale.ToString(), MaxScale.ToString(), " %" } },
			{ "Length", new[] { TableLengthMin.ToString(), TableLengthMax.ToString(), " cm" } },
			{ "Depth", new[] { TableDepthMin.ToString(), TableDepthMax.ToString(), " cm" } },
			{ "Height", new[] { (-Mathf.RoundToInt(TableDropMax * 100f)).ToString(), "+" + (-Mathf.RoundToInt(TableDropMin * 100f)), " cm" } },
			{ "Table toward you", new[] { Mathf.RoundToInt(TableOffsetMin * 100f).ToString(), Mathf.RoundToInt(TableOffsetMax * 100f).ToString(), " cm" } },
			{ "Toward you", new[] { "0", Mathf.RoundToInt(ViseOutMax * 100f).ToString(), " cm" } },
			{ "Items at once", new[] { "1", "16", "" } },
			{ "Pages around", new[] { "0", "10", "" } },
			{ "Around other sets", new[] { "0", "10", "" } },
			{ "How many", new[] { "1", "20", "" } },
			{ "Icons from", new[] { "0", "5000", " MB" } },
		};

		/// <summary>What each setting does: shown at the bottom of the window while its (?) is pointed at.</summary>
		private static readonly Dictionary<string, string> RowHelp = new Dictionary<string, string>
		{
			// SET OPTIONS (each set has its own)
			{ "Set", "Which set you are changing here.\nA green name in the list = the set the board shows now." },
			{ "Columns", "Cells across. Press APPLY to use it.\nWhen shrinking, first move items out of the cells that go away." },
			{ "Rows", "Cells down. Press APPLY to use it.\nWhen shrinking, first move items out of the cells that go away." },
			{ "Board size", "Size of the board and its items, in 5 % steps.\nAt 100 % a cell is 20 cm. Press APPLY to use it." },
			{ "Table", "A table under the board to put items on. Each set has its own." },
			{ "Length", "Table length: 10 cm steps up to 2 m, 50 cm up to 5 m, then 1 m.\nAUTO (the reset button) = as long as the board." },
			{ "Depth", "How far the table reaches toward you, in 5 cm steps." },
			{ "Height", "Table height from the board's bottom edge (+ = higher).\nYou can also drag the clear boxes under the table's front corners." },
			{ "Table toward you", "How far in front of the board the table is." },
			{ "Rounds per cell", "How many rounds one cell holds.\nH3VR: as many as you can hold in one hand.\nEFT LIKE: by caliber (9x19 100, 5.56 80, 12ga 25 ...).\nALL " + AmmoStacks.MaxPerSlot + ": up to " + AmmoStacks.MaxPerSlot + " of any round.\nTaking rounds out gives a handful; the rest stays." },
			// UNIVERSAL OPTIONS (the same for all sets)
			{ "Pointer", "How you point at items (all sets).\nHOLD B / Y: only while holding B / Y (touchpad press with classic\ncontrols), with the game's grab laser. ALWAYS: any time.\nButtons and handles always work with the normal pointer.\nPointed item: its name shows; grip takes it.\nA hand within 10 cm of an item takes it with grip too." },
			{ "Vise", "A stand at the table's front edge for a Modular Workshop platform:\nlet the platform go on the ring to set it in; grab it to take it out.\nThe short bar in front turns it (up to 90 degrees each way).\nOne for all sets. When the board closes or the vise is turned OFF,\nthe platform and its gun are saved and come back next time.\nWith several boards open it is on one of them; when that one closes,\nit comes back on another open board." },
			{ "Left / right", "Where the vise is, left or right of the middle.\nYou can also drag the clear cylinder under it (it clicks into the middle)." },
			{ "Toward you", "How far the vise sticks out toward you.\nON EDGE (0 cm) = its center on the table's front edge.\nYou can also drag the small blocks at its sides." },
			{ "Language", "Language of the (?) texts, the line at the bottom of this window,\nbutton hints and messages on the top display.\nAUTO = the PC's language. Names of buttons and settings stay English." },
			// PERFORMANCE > LOADING
			{ "Items at once", "Items loaded at the same time.\nMore = pages fill faster, but the game may stutter more." },
			// PRELOAD
			{ "Preload", "Loads nearby pages in the background so they open fast.\nThey stay in memory until the game restarts.\nStarts once the page and the vise have loaded;\npauses while the PC has less than 1 GB free." },
			{ "Pages around", "Pages preloaded before and after the current one." },
			{ "Other sets", "Also preloads the page each other set opens on,\nso switching sets is quick." },
			{ "Around other sets", "With Other sets ON: pages preloaded before and after those." },
			// MEMORY
			{ "Keep pages", "Pages you leave stay ready (hidden), so going back is instant.\nThey use little extra memory." },
			{ "How many", "How many pages you left stay ready. The oldest goes first." },
			{ "Last page of each set", "With Keep pages ON: the page you leave when switching sets\nalso stays ready (not counted in How many)." },
			// ICONS
			{ "Use icons", "Heavy items (see Icons from) show as their item spawner picture\nuntil you press one: trigger loads it, grip loads it into your hand.\nOnce loaded, it stays real until you close the game." },
			{ "Icons from", "Items this heavy or heavier show as icons (0 = all), in 10 MB steps.\nThe whole item counts, attachments included." },
			{ "Modular as icons", "Modular Workshop guns show as icons until you trigger\nor grip one, whatever their size (MB)." },
			// below the tabs above
			{ "Preset", "Sets LOADING, PRELOAD, MEMORY and ICONS at once.\nLIGHT: less memory and stutter (4 at once, no preload, 2 pages kept,\nicons from 100 MB, Modular as icons ON).\nSTANDARD: the defaults.\nFAST: pages open sooner but use more memory (16 at once,\n2 pages around (1 around other sets), 6 kept, icons from 300 MB).\nCUSTOM: lit when you changed a value yourself." },
			// DEBUG
			{ "Stats panel", "Memory and loading figures in a panel left of the board." },
			{ "MB on cards", "Each card shows the item's size in MB (orange = shown as an icon)\nand the memory it added when it loaded.\nWhile ON, pages load one item at a time." },
			{ "Detailed log", "Writes more details to the log. Turn on when reporting a problem.\nAlso, every 30 s, a line about the whole game (fps, graphics card),\neven with the board closed." },
		};

		/// <summary>RowHelp in Japanese (LANGUAGE = 日本語, or AUTO on a Japanese PC).</summary>
		private static readonly Dictionary<string, string> RowHelpJa = new Dictionary<string, string>
		{
			// SET OPTIONS (セットごと)
			{ "Set", "変更するセットを選びます。\n名前が緑色 = いまボードに表示しているセット。" },
			{ "Columns", "横のマス数。APPLY で反映します。\n減らすときは、なくなるマスのアイテムを先に移動してください。" },
			{ "Rows", "縦のマス数。APPLY で反映します。\n減らすときは、なくなるマスのアイテムを先に移動してください。" },
			{ "Board size", "ボードとアイテムの大きさ（5 % 刻み）。\n100 % で1マス20 cm。APPLY で反映します。" },
			{ "Table", "アイテムを置けるテーブルをボードの下に出します。セットごとに別々です。" },
			{ "Length", "テーブルの長さ（2 m までは 10 cm、5 m までは 50 cm、その先は 1 m 刻み）。\nAUTO（リセットボタン）= ボードと同じ長さ。" },
			{ "Depth", "テーブルの奥行き（手前方向、5 cm 刻み）。" },
			{ "Height", "ボードの下端からのテーブルの高さ（+ で高く）。\nテーブル手前の両角の下にある透明な箱でも変えられます。" },
			{ "Table toward you", "テーブルをボードからどれだけ手前に出すか。" },
			{ "Rounds per cell", "1マスに入る弾の数。\nH3VR：片手で持てる数まで。\nEFT LIKE：口径ごと（9x19 は100、5.56 は80、12ga は25 など）。\nALL " + AmmoStacks.MaxPerSlot + "：どの弾も" + AmmoStacks.MaxPerSlot + "発まで。\n取り出すと片手分が出て、残りはマスに残ります。" },
			// UNIVERSAL OPTIONS (全セット共通)
			{ "Pointer", "アイテムの指し方（全セット共通）。\nHOLD B / Y：B / Y を押している間だけ、ゲームのグラブレーザーで\n指せます（クラシック操作はタッチパッド押し込み）。ALWAYS：いつでも。\nボタンやハンドルは、どちらでも普段のポインターで使えます。\n指したアイテムは名前が出て、グリップで取れます。\n手前10 cm 以内に手を寄せても、グリップで取れます。" },
			{ "Vise", "テーブル手前の縁に付く、Modular Workshop のプラットフォームの台。\nリングの上で離すとはまり、つかむと外れます。\n手前の短いバーで回せます（左右90度まで）。全セット共通。\nボードを閉じるか OFF にすると、載せた物は保存され次に戻ります。\nボードを複数開いているときは、そのうち1枚にだけ出ます。\nそのボードを閉じると、開いているほかのボードに出直します。" },
			{ "Left / right", "バイスの左右の位置。\n下の透明な円柱でも動かせます（真ん中でカチッと止まります）。" },
			{ "Toward you", "バイスを手前にどれだけ出すか。\nON EDGE（0 cm）= 中心がテーブルの手前の縁。\n横の小さなブロックでも動かせます。" },
			{ "Language", "(?) の説明、この窓の下の一行、ボタンの説明、上の表示の\nメッセージの言語。AUTO：PC の言語。\nボタンや設定の名前は英語のままです。" },
			// PERFORMANCE > LOADING
			{ "Items at once", "同時に読み込むアイテムの数。\n多いほどページが早く埋まりますが、カクつきやすくなります。" },
			// PRELOAD
			{ "Preload", "近くのページを裏で読み込み、早く開けるようにします。\n読み込んだ分は、ゲームを再起動するまでメモリに残ります。\nページとバイスの読み込みが終わってから始め、\nPC の空きメモリが 1 GB を切ると止まります。" },
			{ "Pages around", "今のページの前後、何ページまで先読みするか。" },
			{ "Other sets", "ほかのセットを開いたときのページも先読みして、\nセットの切り替えを速くします。" },
			{ "Around other sets", "Other sets が ON のとき、そのページの前後\n何ページまで先読みするか。" },
			// MEMORY
			{ "Keep pages", "離れたページを隠して残し、戻ったときにすぐ表示します。\n増えるメモリはわずかです。" },
			{ "How many", "残しておくページの数。古いものから消えます。" },
			{ "Last page of each set", "Keep pages が ON のとき、セットを切り替えて離れたページも\n残します（How many の数には入りません）。" },
			// ICONS
			{ "Use icons", "重い（MB が大きい）アイテムを、押すまでアイテムスポナーの絵で\n表示します（Icons from 参照）。トリガーで読み込み、グリップで手に取ります。\n一度読み込んだ物は、ゲームを終えるまで実物のままです。" },
			{ "Icons from", "この MB 以上のアイテムをアイコンで表示します（0 = すべて、10 MB 刻み）。\nアタッチメントも含めたアイテム全体で測ります。" },
			{ "Modular as icons", "Modular Workshop の銃は、MB に関係なく、\nトリガーかグリップを押すまでアイコンで表示します。" },
			// 下の段
			{ "Preset", "LOADING・PRELOAD・MEMORY・ICONS をまとめて設定します。\nLIGHT：メモリとカクつきを抑えます（同時4個、先読みなし、\n残すページ2、100 MB からアイコン、Modular の銃はアイコン）。\nSTANDARD：初期値です。\nFAST：ページが早く開く代わりにメモリを多く使います\n（同時16個、前後2ページ先読み（ほかのセットは前後1ページ）、\n6ページ残す、300 MB からアイコン）。\nCUSTOM：自分で値を変えたときに光ります。" },
			// DEBUG
			{ "Stats panel", "メモリと読み込みの数値を、ボードの左のパネルに出します。" },
			{ "MB on cards", "各カードに、アイテムの MB（オレンジ = アイコン表示）と、\n読み込みで増えたメモリを出します。\nON の間は、ページを1つずつ読み込みます。" },
			{ "Detailed log", "ログに詳しい情報を書き出します。不具合の報告時に ON にしてください。\nボードを閉じていても、30 秒ごとにゲーム全体の様子\n（fps、グラフィックカード）を 1 行書きます。" },
		};
	}
}
