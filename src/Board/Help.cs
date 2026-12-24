using System;
using System.Collections.Generic;
using UnityEngine;

namespace StashBoard
{
	/// <summary>
	/// The help texts of the OPTIONS window's settings, in English and Japanese (LANGUAGE), with each setting's default and, for
	/// numbers, its range. Shown by UpdateHelp (OptionRows.cs): all of it beside a name pointed at for a second, the first sentence at the window's bottom.
	/// Short (the user, a99: most people dislike long texts): only what one does not notice by trying it. A new setting gets a row in RowHelp, RowHelpJa and RowDefault
	/// (and RowRange for a number).
	/// </summary>
	public partial class Board
	{
		/// <summary>The help text of a setting: what it does, then its default and (numbers) its range.</summary>
		private static string HelpFor(string key)
		{
			string help;
			if (!(Ja && RowHelpJa.TryGetValue(key, out help)) && !RowHelp.TryGetValue(key, out help)) return null;
			string more = DefaultAndRange(key, "\n");
			return more.Length > 0 ? help + "\n" + more : help;
		}

		private static string DefaultAndRange(string key, string between)
		{
			string t = "", d;
			if (RowDefault.TryGetValue(key, out d)) t = L("Default: ", "初期値：") + d;
			string[] r;
			if (RowRange.TryGetValue(key, out r)) t += (t.Length > 0 ? between : "") + L("Range: " + r[0] + " ~ " + r[1] + r[2], "範囲：" + r[0] + "～" + r[1] + (r.Length > 3 ? r[3] : r[2]));
			return t;
		}

		/// <summary>The default of each setting, added to its help text (as the value is shown in the window).</summary>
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
			{ "Load time per round", "0.60 s" },
			{ "Unload time per round", "0.40 s" },
			{ "Launcher load time", Bags.DefaultLauncherSeconds + " s" },
			{ "Panel size", Bags.DefaultPanelSize + " %" },
			{ "Auto-return distance", "2.0 m" },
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
			{ "Pages to keep", "3" },
			{ "Last page of each set", "ON" },
			{ "Use icons", "ON" },
			{ "Icons from", "150 MB" },
			{ "Modular as icons", "FIRST TIME" },
			{ "Stats panel", "OFF" },
			{ "MB on cards", "OFF" },
			{ "Detailed log", "OFF" },
			{ "Preset", "STANDARD" },
		};

		/// <summary>
		/// The smallest and largest value of each number setting (and its unit; the fourth: in Japanese), added to its help text under the default. The same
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
			{ "Load time per round", new[] { "0.00", "3.00", " s" } },
			{ "Unload time per round", new[] { "0.00", "3.00", " s" } },
			{ "Launcher load time", new[] { "0", Bags.MaxLauncherSeconds.ToString(), " s, \u221E", " s、\u221E" } },
			{ "Panel size", new[] { Bags.MinPanelSize.ToString(), Bags.MaxPanelSize.ToString(), " %" } },
			{ "Auto-return distance", new[] { "1.0", "20.0", " m" } },
			{ "Pages around", new[] { "0", "10", "" } },
			{ "Around other sets", new[] { "0", "10", "" } },
			{ "Pages to keep", new[] { "1", "20", "" } },
			{ "Icons from", new[] { "0", "5000", " MB" } },
		};

		/// <summary>What each setting does. The first sentence is also shown alone: it should say what the setting is.</summary>
		private static readonly Dictionary<string, string> RowHelp = new Dictionary<string, string>
		{
			// SETS (each set has its own)
			{ "Columns", "Cells across. Press APPLY to use it.\nBefore making it smaller, move the items out of the cells that go away." },
			{ "Rows", "Cells down. Press APPLY to use it.\nBefore making it smaller, move the items out of the cells that go away." },
			{ "Board size", "Size of the board and its items. Press APPLY to use it.\nAt 100 % a cell is 20 cm." },
			{ "Table", "A table under the board to put items on." },
			{ "Length", "Table length.\nAUTO (left end) = as long as the board." },
			{ "Depth", "How far the table reaches toward you." },
			{ "Height", "Table height from the board's bottom edge." },
			{ "Table toward you", "How far in front of the board the table is." },
			{ "Rounds per cell", "How many rounds one cell holds.\nH3VR: one handful.\nEFT LIKE: by caliber (9x19 100, 5.56 80, 12ga 25 ...).\nALL " + AmmoStacks.MaxPerSlot + ": up to " + AmmoStacks.MaxPerSlot + " of any round." },
			{ "Load time per round", "How long a bag's ammo panel takes to load one round (0 = at once)." },
			{ "Launcher load time", "How long a bag's ammo panel takes to load\na single-use launcher (M72, RPG-26 ...).\n0 = at once. \u221E (right end) = cannot be loaded there." },
			{ "Unload time per round", "How long a bag's ammo panel takes to unload one round (0 = at once)." },
			{ "Panel size", "Size of all bags' panels and pouch windows." },
			{ "Auto-return distance", "How far you can go from an open bag before it closes.\nLocked in the air, it is unlocked too:\na harnessed bag goes back to its slot, others fall." },
			// GENERAL (the same for all sets)
			{ "Pointer", "How you point at items.\nHOLD B / Y: the pointer shows while you hold B / Y\n(classic controls: touchpad press).\nALWAYS: the pointer always shows." },
			{ "Vise", "A stand at the table's front edge for a Modular Workshop platform.\nLet the platform go on the ring to set it in; grab it to take it out.\nIt and its gun are saved. Only one board shows the vise." },
			{ "Left / right", "Where the vise is, left or right of the middle." },
			{ "Toward you", "How far the vise sticks out toward you." },
			{ "Language", "Language of explanations and messages. AUTO = the PC's language.\nNames of buttons and settings stay English." },
			// PERFORMANCE > LOADING
			{ "Items at once", "Items loaded at the same time.\nMore = pages fill faster, but the game may stutter more." },
			// PRELOAD
			{ "Preload", "Loads nearby pages in the background so they open fast.\nThey stay in memory until the game restarts.\nPauses while the PC has less than 2 GB free." },
			{ "Pages around", "Pages preloaded before and after the current one." },
			{ "Other sets", "Also preloads the page each other set opens on." },
			{ "Around other sets", "Pages preloaded before and after those of the other sets." },
			// MEMORY
			{ "Keep pages", "Pages you leave stay ready (hidden), so going back is instant." },
			{ "Pages to keep", "How many of the pages you left stay ready." },
			{ "Last page of each set", "The page you leave when switching sets also stays ready.\nNot counted in Pages to keep." },
			// ICONS
			{ "Use icons", "Heavy items show as a picture until you press one.\nTrigger loads it, grip loads it into your hand." },
			{ "Icons from", "Items this heavy or heavier show as icons (0 = all).\nAttachments count too." },
			{ "Modular as icons", "Modular Workshop guns and magazines show as icons until you press one.\nFIRST TIME: only until their parts have been read once\n(with ModulWorkshop Optimizer; without it, same as OFF).\nALWAYS: every modular gun." },
			// at the left
			{ "Preset", "Sets LOADING, PRELOAD, MEMORY and ICONS at once.\nLIGHT: less memory and stutter.\nSTANDARD: the defaults.\nFAST: pages open sooner, but use more memory.\nCUSTOM: your own values, as you last changed them." },
			// DEBUG
			{ "Stats panel", "Memory and loading figures in a panel left of the board.\nThe top display also shows how far PRELOAD is." },
			{ "MB on cards", "Each card shows the item's size in MB and the memory it added.\nOrange = shown as an icon. ( ) = about what its parts will add.\nWhile ON, pages load one item at a time." },
			{ "Detailed log", "Writes more details to the log. Turn on when reporting a problem." },
		};

		/// <summary>RowHelp in Japanese (LANGUAGE = 日本語, or AUTO on a Japanese PC).</summary>
		private static readonly Dictionary<string, string> RowHelpJa = new Dictionary<string, string>
		{
			// SETS (セットごと)
			{ "Columns", "横のマス数。APPLY で反映します。\n減らす前に、なくなるマスのアイテムをほかの場所へ移してください。" },
			{ "Rows", "縦のマス数。APPLY で反映します。\n減らす前に、なくなるマスのアイテムをほかの場所へ移してください。" },
			{ "Board size", "ボードとアイテムの大きさ。APPLY で反映します。\n100 % で 1 マス 20 cm。" },
			{ "Table", "アイテムを置けるテーブルをボードの下に出します。" },
			{ "Length", "テーブルの長さ。\nAUTO（左端）= ボードと同じ長さ。" },
			{ "Depth", "テーブルの奥行き。" },
			{ "Height", "ボードの下端からのテーブルの高さ。" },
			{ "Table toward you", "テーブルをボードからどれだけ手前に出すか。" },
			{ "Rounds per cell", "1 マスに入る弾の数。\nH3VR：片手で持てる数。\nEFT LIKE：口径ごと（9x19 は 100、5.56 は 80、12ga は 25 など）。\nALL " + AmmoStacks.MaxPerSlot + "：どの弾も " + AmmoStacks.MaxPerSlot + " 発。" },
			{ "Load time per round", "バッグの弾薬パネルで、1 発込めるのにかかる時間（0 = すぐ）。" },
			{ "Launcher load time", "バッグの弾薬パネルで、\n使い捨てランチャー（M72、RPG-26 など）に込めるのにかかる時間。\n0 = すぐ。\u221E（右端）= そこでは込められない。" },
			{ "Unload time per round", "バッグの弾薬パネルで、1 発抜くのにかかる時間（0 = すぐ）。" },
			{ "Panel size", "すべてのバッグのパネルとポーチの窓の大きさ。" },
			{ "Auto-return distance", "開いたバッグからこれ以上離れると、自動で閉じます。\n空中に固定したバッグは固定も解け、\nハーネスしてあればスロットに戻り、なければ落ちます。" },
			// GENERAL (全セット共通)
			{ "Pointer", "アイテムの指し方。\nHOLD B / Y：B / Y を押している間だけポインターが出ます\n（クラシック操作はタッチパッド押し込み）。\nALWAYS：いつでもポインターが出ます。" },
			{ "Vise", "テーブル手前の縁に付く、Modular Workshop のプラットフォームの台。\nリングの上で離すとはまり、つかむと外れます。\n載せた物は銃ごと保存されます。出るのは 1 枚のボードだけです。" },
			{ "Left / right", "バイスの左右の位置。" },
			{ "Toward you", "バイスを手前にどれだけ出すか。" },
			{ "Language", "説明とメッセージの言語。AUTO = PC の言語。\nボタンや設定の名前は英語のままです。" },
			// PERFORMANCE > LOADING
			{ "Items at once", "同時に読み込むアイテムの数。\n多いほどページが早く埋まりますが、カクつきやすくなります。" },
			// PRELOAD
			{ "Preload", "近くのページを裏で読み込み、早く開けるようにします。\n読み込んだ分は、ゲームを再起動するまでメモリに残ります。\nPC の空きメモリが 2 GB を切ると止まります。" },
			{ "Pages around", "今のページの前後、何ページまで先読みするか。" },
			{ "Other sets", "ほかのセットを開いたときのページも先読みします。" },
			{ "Around other sets", "ほかのセットのページの前後、何ページまで先読みするか。" },
			// MEMORY
			{ "Keep pages", "離れたページを隠して残し、戻ったときにすぐ表示します。" },
			{ "Pages to keep", "残しておくページの数。" },
			{ "Last page of each set", "セットを切り替えて離れたページも残します。\nPages to keep の数には入りません。" },
			// ICONS
			{ "Use icons", "重いアイテムを、押すまで絵で表示します。\nトリガーで読み込み、グリップで手に取ります。" },
			{ "Icons from", "この MB 以上のアイテムをアイコンで表示します（0 = すべて）。\nアタッチメントも含みます。" },
			{ "Modular as icons", "Modular Workshop の銃やマガジンを、押すまでアイコンで表示します。\nFIRST TIME：部品を一度読み込むまでの間だけ\n（ModulWorkshop Optimizer 用。なければ OFF と同じ）。\nALWAYS：いつも。" },
			// 左の段
			{ "Preset", "LOADING・PRELOAD・MEMORY・ICONS をまとめて設定します。\nLIGHT：メモリとカクつきを抑えます。\nSTANDARD：初期値です。\nFAST：ページが早く開きますが、メモリを多く使います。\nCUSTOM：最後に自分で変えた値です。" },
			// DEBUG
			{ "Stats panel", "メモリと読み込みの数値を、ボードの左のパネルに出します。\n上の表示にも、先読みの進み具合が出ます。" },
			{ "MB on cards", "各カードに、アイテムの MB と、読み込みで増えたメモリを出します。\nオレンジ = アイコン表示。( ) = 部品で増えるおおよその量。\nON の間は、アイテムを 1 つずつ読み込みます。" },
			{ "Detailed log", "ログに詳しい情報を書き出します。不具合の報告時に ON にしてください。" },
		};
	}
}
