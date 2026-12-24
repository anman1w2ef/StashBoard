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
	/// Building the board: the housing, the grid screen, the top display, the side panel, the buttons and the handles.
	/// Drawing helpers (meshes, materials) are in Drawing.cs, texts in Text.cs, the table in Table.cs.
	/// </summary>
	public partial class Board
	{
		// ---------- building the board ----------

		private void BuildVisuals()
		{
			_matCells = MakeMat(Color.white, QCells);
			_matCards = MakeMat(Color.white, QCards);
			_matFootprint = MakeMat(Color.white, QFootprint);
			_matNextRound = MakeMat(Color.white, QButton);
			_matTooltipVtx = MakeMat(Color.white, QTooltip);
			_matTray = MakeSolidMat(_pal.Tray);
			_matFrame = MakeSolidMat(_pal.Frame);
			_matScreen = MakeSolidMat(Color.Lerp(_pal.Screen, Color.black, 0.3f));
			_matHandle = MakeSolidMat(Color.Lerp(_pal.Frame, Color.black, 0.45f));
			_matHandleHover = MakeSolidMat(_pal.Accent);
			_matHandleKnob = MakeSolidMat(Color.Lerp(_pal.Frame, Color.white, 0.22f));
			_matHandleKnobHover = MakeSolidMat(Color.Lerp(_pal.Accent, Color.white, 0.15f));
			_matBolt = MakeSolidMat(_pal.Bolt);
			// Buttons: the body mesh carries the shading (lighter rim on top, darker toward the bottom), the material its color
			_matButton = MakeMat(Tint(_pal.Button), QButton);
			_matButtonHover = MakeMat(Tint(Color.Lerp(_pal.Button, _pal.Accent, 0.30f)), QButton);
			_matButtonLit = MakeMat(Tint(_pal.Accent * 0.56f), QButton);
			_matButtonDanger = MakeMat(Tint(new Color(0.44f, 0.11f, 0.09f)), QButton);
			_matGear = MakeMat(Tint(Color.Lerp(_pal.Button, Color.white, 0.16f)), QButton);
			_matScreenFx = MakeMat(Color.white, QScreenFx);
			_matIcon = MakeMat(Color.white, QTextShadow);
			_matBin = MakeMat(Tint(new Color(0.28f, 0.09f, 0.075f)), QButton); // the buttons' body in a quiet red (a45 ~ a47 dark with a red edge: not one of them, the user)
			_matBinHot = MakeMat(Tint(new Color(0.62f, 0.14f, 0.10f)), QButton);
			_matVignette = MakeMat(Color.white, QFootprint);
			_matTrashOutline = MakeMat(Color.white, QFootprint);
			_matOverlay = MakeMat(new Color(0f, 0f, 0f, 0.50f), QOverlay);
			_matDialog = MakeMat(Color.white, QDialog);
			_matDlgButton = MakeMat(Color.white, QDialogButton); // these four: colors in WinButtons (Look.cs)
			_matDlgButtonHover = MakeMat(Color.white, QDialogButton);
			_matDlgButtonOff = MakeMat(Color.white, QDialogButton);
			_matDlgButtonLit = MakeMat(Color.white, QDialogButton); // and an accent bar (AddLitBar)
			_matSelect = MakeMat(Color.white, QButton);
			WinButtons();
			_matDlgDanger = MakeMat(Tint(new Color(0.36f, 0.09f, 0.075f)), QDialogButton);
			_matDlgIcon = MakeMat(Color.white, QDialogText);
			_matDlgKnob = MakeMat(Color.white, QDialogKnob);
			_matDlgInset = MakeMat(Color.white, QDialogInset);

			_font = (Font)Resources.GetBuiltinResource(typeof(Font), "Arial.ttf");
			string ascii = "";
			for (int ch = 32; ch < 127; ch++) ascii += (char)ch;
			_font.RequestCharactersInTexture(ascii, 64);
			_font.RequestCharactersInTexture(ascii, 64, FontStyle.Bold);
			_textMat = MakeTextMaterial(QText);
			_textShadowMat = MakeTextMaterial(QTextShadow);
			_tooltipTextMat = MakeTextMaterial(QTooltipText);
			_dlgTextMat = MakeTextMaterial(QDialogText);
			Font.textureRebuilt += OnFontTextureRebuilt;

			float u = _ui;

			// ---- The tray (like H3VR2's stash): solid gray housing, raised frames, black screens
			float sx = _bw / 2f + 0.006f * u;              // grid screen half width
			float syTop = _bh / 2f + 0.006f * u;           // grid screen top
			float syBot = -_bh / 2f - 0.006f * u;          // grid screen bottom
			float hx = Mathf.Max(sx, 0.40f * u);           // half width of the tray around the grid (room for the bottom buttons on small grids)
			float ft = 0.012f * u;      // frame thickness
			const float fd = 0.014f;    // how far the frames stick out
			float fz = 0.001f - fd / 2f;
			// Top row: item display over the grid (name / size of the pointed item); over the panel: page set + options
			_headH = 0.075f * u;
			float headBot = syTop + ft + 0.014f * u;
			float headTop = headBot + _headH;
			_headMidY = (headBot + headTop) / 2f;
			// Right-hand panel
			_panelW = 0.56f * u;
			float px0 = hx + ft + 0.03f * u;
			_panelCx = px0 + _panelW / 2f;
			float pBot = Mathf.Min(syBot, syTop - 0.44f * u);   // the panel is at least this tall
			_panelBot = pBot;
			_trayTop = headTop + ft + 0.02f * u;
			_trayBot = Mathf.Min(syBot - ft - 0.02f * u, pBot - ft - 0.02f * u); // (the page bar is above the board now)
			_trayL = -hx - 0.029f * u;
			_trayGridR = hx + ft + 0.02f * u;
			_trayPanelR = px0 + _panelW + ft + 0.02f * u;
			const float trayDepth = HousingDepth;
			float bi = 0.009f * u; // screws in the corners of the housing
			// a small board (a side panel's page or slot, a bag's panel) shows no housing, screws or handles (HideForMini): not made for it (a104)
			if (!_small) AddBolt(new Vector3(_trayL + bi, _trayTop - bi, 0f), null, 0);
			if (!_small) AddBolt(new Vector3(_trayL + bi, _trayBot + bi, 0f), null, 1);
			_boltsGridRight = new GameObject("BoltsGridRight");
			_boltsGridRight.transform.SetParent(transform, false);
			if (!_small)
			{
				AddBolt(new Vector3(_trayGridR - bi, _trayTop - bi, 0f), _boltsGridRight.transform, 2);
				AddBolt(new Vector3(_trayGridR - bi, _trayBot + bi, 0f), _boltsGridRight.transform, 3);
				// Housing around the grid, open behind it: a box 20 cm deep, so items reaching behind the grid's face
				// are not cut off; its back is the dark screen
				float zc = 0.001f + trayDepth / 2f;
				float L = _trayL, R = _trayGridR, T = _trayTop, B = _trayBot;
				MakeCube("TrayTop", new Vector3((L + R) / 2f, (syTop + T) / 2f, zc), new Vector3(R - L, T - syTop, trayDepth), _matTray);
				MakeCube("TrayBottom", new Vector3((L + R) / 2f, (B + syBot) / 2f, zc), new Vector3(R - L, syBot - B, trayDepth), _matTray);
				MakeCube("TrayLeft", new Vector3((L - sx) / 2f, (syTop + syBot) / 2f, zc), new Vector3(-sx - L, syTop - syBot, trayDepth), _matTray);
				MakeCube("TrayRight", new Vector3((sx + R) / 2f, (syTop + syBot) / 2f, zc), new Vector3(R - sx, syTop - syBot, trayDepth), _matTray);
				const float darkT = 0.004f;
				{
					// its inner walls: dark as its back (up to a45 in the housing's green, which showed through the cards at the edges)
					const float liner = 0.002f;
					float h = syTop - syBot, my = (syTop + syBot) / 2f, lz = 0.001f + WellDepth / 2f;
					MakeCube("WellTop", new Vector3(0f, syTop - liner / 2f, lz), new Vector3(sx * 2f, liner, WellDepth), _matScreen);
					MakeCube("WellBottom", new Vector3(0f, syBot + liner / 2f, lz), new Vector3(sx * 2f, liner, WellDepth), _matScreen);
					MakeCube("WellLeft", new Vector3(-sx + liner / 2f, my, lz), new Vector3(liner, h, WellDepth), _matScreen);
					MakeCube("WellRight", new Vector3(sx - liner / 2f, my, lz), new Vector3(liner, h, WellDepth), _matScreen);
				}
				// back of the well: dark toward you, housing color seen from behind
				MakeCube("WellBack", new Vector3(0f, (syTop + syBot) / 2f, 0.001f + WellDepth + darkT / 2f), new Vector3(sx * 2f, syTop - syBot, darkT), _matScreen);
				MakeCube("WellBackOuter", new Vector3(0f, (syTop + syBot) / 2f, 0.001f + (WellDepth + darkT + trayDepth) / 2f), new Vector3(sx * 2f, syTop - syBot, trayDepth - WellDepth - darkT), _matTray);
			}
			MakeFrame("Frame", 0f, sx, syTop, syBot, ft, fd, fz, null);
			// the grid's face: not drawn (you look into the box), still what the pointer hits
			GameObject screen = MakeQuad("Screen", new Vector3(0f, (syTop + syBot) / 2f, 0.0005f), new Vector2(sx * 2f, syTop - syBot), _matScreen);
			screen.GetComponent<MeshRenderer>().enabled = false;
			AddPointable(screen, BoardPointable.PointKind.Surface, null);
			GameObject wellFx = BuildScreenFx("ScreenFx", null, -sx, syBot, sx, syTop, null);
			wellFx.transform.localPosition = new Vector3(0f, 0f, 0.001f + WellDepth - 0.0004f);
			MakeFrame("HeadFrame", 0f, hx, headTop, headBot, ft, fd, fz, null);
			MakeQuad("HeadScreen", new Vector3(0f, _headMidY, 0.0005f), new Vector2(hx * 2f, _headH), _matScreen);
			{
				// top display: accent bar in front of the text
				float ax0 = -hx + 0.010f * u, ay0 = headBot + _headH * 0.18f, ay1 = headTop - _headH * 0.18f;
				Color ac = Seen(_pal.Accent);
				BuildScreenFx("HeadFx", null, -hx, headBot, hx, headTop,
					(v, c, t) => AddQuad(v, c, t, ax0, ay0, ax0 + 0.0035f * u, ay1, ac, ac, ac, ac));
			}
			float hx0 = -hx + 0.024f * u;
			_headTextW = 2f * hx - 0.046f * u; // from the title's left edge to the info text's right edge
			_headTitle = MakeText("HeadTitle", new Vector3(hx0, headBot + _headH * 0.66f, -0.003f), 0.0030f * u, TextAnchor.MiddleLeft);
			_headTitle.fontStyle = FontStyle.Bold;
			_headSub = MakeText("HeadSub", new Vector3(hx0, headBot + _headH * 0.27f, -0.003f), 0.0022f * u, TextAnchor.MiddleLeft);
			_headSub.color = new Color(0.80f, 0.84f, 0.90f, 1f);
			_infoText = MakeText("InfoText", new Vector3(hx - 0.022f * u, headBot + _headH * 0.27f, -0.003f), 0.0020f * u, TextAnchor.MiddleRight);
			_infoText.color = new Color(0.72f, 0.75f, 0.80f, 1f);
			// right column above it: how the page came (flashes when it opens), and above that how far preload is
			_srcRightX = hx - 0.022f * u;
			_srcY = headBot + _headH * 0.58f;
			_srcSize = 0.0024f * u;
			_headSource = MakeText("HeadSource", new Vector3(_srcRightX, _srcY, -0.003f), _srcSize, TextAnchor.MiddleCenter);
			_headSource.fontStyle = FontStyle.Bold;
			_headSource.text = "";
			_headPreload = MakeText("HeadPreload", new Vector3(_srcRightX, headBot + _headH * 0.86f, -0.003f), 0.0017f * u, TextAnchor.MiddleRight);
			_headPreload.text = "";
			_preloadLineShown = null; // a new text: filled in again
			_preloadLineKey = int.MinValue;

			// ---- Right-hand panel (can be folded away with the < / > button)
			_panelRoot = new GameObject("Panel");
			_panelRoot.transform.SetParent(transform, false);
			Transform pr = _panelRoot.transform;
			ToParent(MakeCube("TrayPanel", new Vector3((_trayGridR + _trayPanelR) / 2f, (_trayTop + _trayBot) / 2f, 0.001f + trayDepth / 2f), new Vector3(_trayPanelR - _trayGridR, _trayTop - _trayBot, trayDepth), _matTray), pr);
			// Page set selector [ V | Set1 ] and the options button (gray square with a gear) in the top row
			float gs = _headH;
			float selW = _panelW - gs - 0.012f * u;
			MakeFrame("SetFrame", _panelCx, _panelW / 2f, headTop, headBot, ft, fd, fz, pr);
			_groupButton = AddButton(GroupLabel(), new Vector3(px0 + selW / 2f, _headMidY, -0.002f), new Vector2(selW, _headH), ToggleDropdown, 0, pr);
			SetHitPad(_groupButton, ft + 0.006f * u); // hit area out to the frame
			_groupButton.Normal = _matSelect;
			_groupButton.Renderer.sharedMaterial = _matSelect;
			_groupButton.Label.anchor = TextAnchor.MiddleLeft;
			_groupButton.Label.characterSize = 0.0030f * u;
			_groupButton.Label.transform.localPosition = new Vector3(px0 + 0.075f * u, _headMidY, -0.004f);
			MakeMeshObject("SetV", pr, new Vector3(px0 + 0.032f * u, _headMidY, -0.004f), Own(ArrowMesh(0.024f * u, 0.016f * u, 2, new Color(0.92f, 0.93f, 0.90f, 1f))), _matIcon);
			ToParent(MakeQuad("SetSeparator", new Vector3(px0 + 0.058f * u, _headMidY, -0.0035f), new Vector2(0.003f * u, _headH * 0.62f), _matIcon), pr);
			BoardButton gear = AddButton("", new Vector3(px0 + _panelW - gs / 2f, _headMidY, -0.002f), new Vector2(gs, gs), OpenOptionsFresh, 0, pr);
			_gearButton = gear;
			SetHitPad(gear, ft * 0.5f);
			gear.Normal = _matGear;
			gear.Renderer.sharedMaterial = _matGear;
			GameObject gearIcon = new GameObject("GearIcon");
			gearIcon.transform.SetParent(pr, false);
			gearIcon.transform.localPosition = new Vector3(px0 + _panelW - gs / 2f, _headMidY, -0.004f);
			gearIcon.AddComponent<MeshFilter>().sharedMesh = Own(GearMesh(gs * 0.36f, gs * 0.27f, gs * 0.11f, 8, new Color(0.88f, 0.89f, 0.91f, 1f)));
			MeshRenderer gir = gearIcon.AddComponent<MeshRenderer>();
			gir.sharedMaterial = _matIcon;
			gir.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			gir.receiveShadows = false;
			// Utility area (room for more tools), trash in the bottom-right corner
			MakeFrame("PanelFrame", _panelCx, _panelW / 2f, syTop, pBot, ft, fd, fz, pr);
			GameObject panel = MakeQuad("PanelScreen", new Vector3(_panelCx, (syTop + pBot) / 2f, 0.0005f), new Vector2(_panelW, syTop - pBot), _matScreen);
			ToParent(panel, pr);
			AddPointable(panel, BoardPointable.PointKind.Surface, null);
			BuildScreenFx("PanelFx", pr, px0, pBot, px0 + _panelW, syTop, null);
			AddBolt(new Vector3(_trayPanelR - bi, _trayTop - bi, 0f), pr, 4);
			AddBolt(new Vector3(_trayPanelR - bi, _trayBot + bi, 0f), pr, 5);
			float binW = 0.17f * u, binH = 0.12f * u, bth = 0.045f * u;
			_binSize = new Vector2(binW, binH);
			_binCenter = new Vector3(px0 + 0.012f * u + binW / 2f, pBot + 0.012f * u + binH / 2f, -0.002f);
			GameObject bin = MakeButtonBody("Bin", _binCenter, _binSize, _matBin, true);
			ToParent(bin, pr);
			_binRenderer = bin.GetComponent<MeshRenderer>();
			MakeMeshObject("BinIcon", pr, _binCenter + new Vector3(0f, 0.027f * u, -0.003f),
				Own(TrashIconMesh(0.042f * u, new Color(0.93f, 0.94f, 0.91f, 1f), Seen(new Color(0.36f, 0.11f, 0.09f, 1f)))), _matIcon);
			TextMesh bt = MakeText("BinLabel", _binCenter + new Vector3(0f, -0.014f * u, -0.003f), 0.0025f * u, TextAnchor.MiddleCenter);
			bt.text = "TRASH";
			bt.fontStyle = FontStyle.Bold;
			ToParent(bt.gameObject, pr);
			TextMesh bt2 = MakeText("BinHelp", _binCenter + new Vector3(0f, -0.040f * u, -0.003f), 0.0016f * u, TextAnchor.MiddleCenter);
			_binHelp = bt2; // its text: ApplyHints (Lang.cs)
			bt2.alignment = TextAlignment.Center;
			bt2.color = Seen(new Color(0.82f, 0.76f, 0.73f, 1f));
			ToParent(bt2.gameObject, pr);
			_trashButton = AddButton("TRASH MODE", new Vector3(_binCenter.x, _binCenter.y + binH / 2f + 0.012f * u + bth / 2f, -0.002f), new Vector2(binW, bth), ToggleTrashMode, 0, pr);
			_trashButton.LitMat = _matButtonDanger;
			_trashButton.Label.characterSize = 0.0025f * u;
			// Clear the table: right of TRASH / TRASH MODE, as tall as both; press twice (the first press asks)
			float ctTop = _trashButton.LocalPos.y + bth / 2f, ctBot = _binCenter.y - binH / 2f;
			// UNLOAD TABLE in the upper half of that place
			float tbH = (ctTop - ctBot - 0.012f * u) / 2f, tbX = _binCenter.x + binW + 0.012f * u;
			_unloadTableButton = AddButton("UNLOAD TABLE", new Vector3(tbX, ctTop - tbH / 2f, -0.002f), new Vector2(binW, tbH), PressUnloadTable, 0, pr);
			_unloadTableButton.Label.characterSize = 0.0025f * u;
			_clearTableButton = AddButton(ClearTableLabel, new Vector3(tbX, ctBot + tbH / 2f, -0.002f), new Vector2(binW, tbH), PressClearTable, 0, pr);
			_clearTableButton.LitMat = _matButtonDanger;
			_clearTableButton.Label.characterSize = 0.0025f * u;
			// small page view: the panel above TRASH MODE (built once the arrow icons exist, below)
			_miniX0 = px0 + 0.012f * u;
			_miniX1 = px0 + _panelW - 0.012f * u;
			_miniTop = syTop - 0.012f * u;
			_miniBot = ctTop + 0.016f * u;

			// Empty cells: thin frames on the black screen (occupied cells smaller and fainter)
			GameObject cells = new GameObject("Cells");
			cells.transform.SetParent(transform, false);
			cells.transform.localPosition = new Vector3(0f, 0f, -0.0005f);
			_cellMesh = Own(new Mesh());
			_cellMesh.name = "StashBoardCells";
			cells.AddComponent<MeshFilter>().sharedMesh = _cellMesh;
			MeshRenderer cr = cells.AddComponent<MeshRenderer>();
			cr.sharedMaterial = _matCells;
			cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			cr.receiveShadows = false;
			RebuildCells();

			// Page bar on top of the board, centered on it (moved when the side panel folds):
			// [+PAGE] [-PAGE]  ...  [<] PAGE 1 / 3 [>]  ...  [CLOSE]
			_pageBarRoot = new GameObject("PageBar");
			_pageBarRoot.transform.SetParent(transform, false);
			Transform pbr = _pageBarRoot.transform;
			_pageBarButtons.Clear();
			float barH = 0.078f * u;
			float by = _trayTop + barH / 2f;
			ToParent(MakeCube("PageBarTray", new Vector3(0f, by, 0.001f + trayDepth / 2f), new Vector3(hx * 2f + 0.05f * u, barH, trayDepth), _matTray), pbr);
			{
				// recessed channel the bottom buttons sit in
				List<Vector3> v = new List<Vector3>();
				List<Color> c = new List<Color>();
				List<int> t = new List<int>();
				float cw = hx * 2f + 0.012f * u, ch = 0.062f * u;
				AddRoundRect(v, c, t, Vector2.zero, cw, ch, 0.012f * u, new Color(0f, 0f, 0f, 0.42f), new Color(0f, 0f, 0f, 0.22f), true, 0.0018f * u, new Color(1f, 1f, 1f, 0.06f));
				Mesh cm = Own(new Mesh());
				ApplyMesh(cm, v, c, t);
				MakeMeshObject("ButtonChannel", pbr, new Vector3(0f, by, -0.0005f), cm, _matScreenFx);
			}
			Vector2 wide = new Vector2(0.11f * u, 0.045f * u);
			Vector2 small = new Vector2(0.07f * u, 0.045f * u);
			BoardButton addP = AddButton("+PAGE", new Vector3(-hx + wide.x / 2f, by, -0.002f), wide, AddPage, 0, pbr);
			addP.Label.text = "<size=104>+</size>  PAGE";
			BoardButton delP = AddButton("-PAGE", new Vector3(-hx + wide.x * 1.5f + 0.008f * u, by, -0.002f), wide, DeletePage, 0, pbr);
			delP.Label.text = "<size=104>\u2212</size>  PAGE";
			Color arrowCol = new Color(0.93f, 0.94f, 0.91f, 1f);
			_arrowLeft = Own(ArrowMesh(0.024f * u, 0.019f * u, 3, arrowCol));
			_arrowRight = Own(ArrowMesh(0.024f * u, 0.019f * u, 1, arrowCol));
			BoardButton prevP = AddButton("", new Vector3(-0.115f * u, by, -0.002f), small, () => ChangePage(-1), 0, pbr);
			AttachIcon(prevP, _arrowLeft);
			BoardButton nextP = AddButton("", new Vector3(0.115f * u, by, -0.002f), small, () => ChangePage(1), 0, pbr);
			AttachIcon(nextP, _arrowRight);
			BoardButton closeB = AddButton("CLOSE", new Vector3(hx - wide.x / 2f, by, -0.002f), wide, CloseBoard, 0, pbr);
			_pageBarButtons.AddRange(new[] { addP, delP, prevP, nextP, closeB });
			_pageText = MakeText("PageText", new Vector3(0f, by, -0.003f), 0.0030f * u, TextAnchor.MiddleCenter);
			_pageText.fontStyle = FontStyle.Bold;
			ToParent(_pageText.gameObject, pbr);

			if (!IsMini) BuildMiniPanel(pr); // the side panel's small page view

			// Fold / unfold the right panel: outside the top-right corner
			_panelButton = AddButton("", Vector3.zero, new Vector2(0.065f * u, 0.065f * u), TogglePanel);
			_panelIcon = AttachIcon(_panelButton, _arrowLeft);
			SetHitPad(_panelButton, 0.03f * u);
			// Reset the angle: right under it
			_resetButton = AddButton("", Vector3.zero, new Vector2(0.065f * u, 0.065f * u), ResetAngle);
			AttachIcon(_resetButton, Own(ResetIconMesh(0.019f * u, 0.0045f * u, new Color(0.93f, 0.94f, 0.91f, 1f))));
			SetHitPad(_resetButton, 0.02f * u);
			// Lock the controls: right under the reset button
			_lockButton = AddButton("", Vector3.zero, new Vector2(0.065f * u, 0.065f * u), ToggleControlLock);
			_lockClosed = Own(PadlockMesh(0.042f * u, true, new Color(0.93f, 0.94f, 0.91f, 1f)));
			_lockOpen = Own(PadlockMesh(0.042f * u, false, new Color(0.93f, 0.94f, 0.91f, 1f)));
			_lockIcon = AttachIcon(_lockButton, _lockOpen);
			SetHitPad(_lockButton, 0.02f * u);
			_matHandleLocked = MakeSolidMat(Color.Lerp(_pal.Frame, Color.black, 0.65f));
			_matTableKnobLocked = MakeMat(new Color(0.5f, 0.5f, 0.5f, 0.10f), QTable);

			if (!_small) BuildHandles();
			BuildTrashEffects(sx, syTop, syBot);

			// Item name window
			_tooltipRoot = new GameObject("Tooltip");
			_tooltipRoot.transform.SetParent(transform, false);
			_tooltipBack = new GameObject("TooltipBack");
			_tooltipBack.transform.SetParent(_tooltipRoot.transform, false);
			_tooltipMesh = Own(new Mesh());
			_tooltipBack.AddComponent<MeshFilter>().sharedMesh = _tooltipMesh;
			MeshRenderer tr = _tooltipBack.AddComponent<MeshRenderer>();
			tr.sharedMaterial = _matTooltipVtx;
			tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			tr.receiveShadows = false;
			_tooltipText = MakeText("TooltipText", Vector3.zero, 0.0024f * u, TextAnchor.MiddleLeft);
			_tooltipText.GetComponent<MeshRenderer>().sharedMaterial = _tooltipTextMat;
			_tooltipText.transform.SetParent(_tooltipRoot.transform, false);
			_tooltipRoot.SetActive(false);

			// the side panel's small page view has no panel of its own; a board rebuilt or opened from a scene save: as it was there
			_panelOpen = !IsMini && (_carried != null && _carried.PanelOpen >= 0 ? _carried.PanelOpen == 1 : !Data.PanelClosed);
			ApplyPanelLayout();
		}

		private static void ToParent(GameObject go, Transform parent)
		{
			if (go != null && parent != null) go.transform.SetParent(parent, true);
		}

		/// <summary>
		/// Handles (grip, by touching or pointing). Left and right: the bars move the board up/down, the knob turns it left/right.
		/// Bottom: the bars move it left/right, the knob tilts it. Turning is measured against the world; the board never rolls.
		/// </summary>
		private void BuildHandles()
		{
			float u = _ui;
			float hw = 0.03f * u;                         // bar thickness
			float knob = 0.05f * u;                       // knob length (same thickness as the bars)
			float gap = 0.008f * u;
			// Vertical handles (left, right), centered on the whole board's height. Knob = tilt (about the left-right axis through it).
			float cy = (_trayTop + _trayBot) / 2f;
			float hh = Mathf.Min(Mathf.Max(_trayTop - _trayBot, 0.30f * u) * 0.6f, 0.44f * u);
			float clearTop = _headMidY - 0.065f * u * 2.5f - 0.014f * u * 2f - 0.02f * u; // under the fold, reset and lock buttons
			hh = Mathf.Max(0.20f * u, Mathf.Min(hh, 2f * (clearTop - cy)));
			float seg = Mathf.Max(0.05f * u, (hh - knob - gap * 2f) / 2f);
			float segOff = knob / 2f + gap + seg / 2f;
			_barSeg = seg;
			for (int side = 0; side < 2; side++)
			{
				float x = side == 0 ? _trayL - hw / 2f - 0.006f * u : 0f; // the right one is placed by ApplyPanelLayout
				List<BoardButton> g = side == 1 ? _rightHandle : null;
				AddHandlePart("HandleUp", new Vector3(x, cy + segOff, 0.012f), new Vector3(hw, seg, 0.03f), HandleMode.MoveY, 0, g, 0f);
				AddHandlePart("HandleTilt", new Vector3(x, cy, 0.012f), new Vector3(hw, knob, 0.03f), HandleMode.Pitch, 0, g, 0f);
				AddHandlePart("HandleDown", new Vector3(x, cy - segOff, 0.012f), new Vector3(hw, seg, 0.03f), HandleMode.MoveY, 2, g, 0f);
			}
			// Bottom handle, centered on the whole board's width (placed by ApplyPanelLayout). Knob = turn (about the vertical through it).
			float hl = Mathf.Min(Mathf.Max(_trayGridR - _trayL, 0.6f * u) * 0.6f, 0.58f * u);
			float hseg = Mathf.Max(0.05f * u, (hl - knob - gap * 2f) / 2f);
			float hOff = knob / 2f + gap + hseg / 2f;
			float y = _trayBot - hw / 2f - 0.006f * u;
			AddHandlePart("HandleLeft", new Vector3(-hOff, y, 0.012f), new Vector3(hseg, hw, 0.03f), HandleMode.MoveX, 3, _bottomHandle, -hOff);
			AddHandlePart("HandleTurn", new Vector3(0f, y, 0.012f), new Vector3(knob, hw, 0.03f), HandleMode.Yaw, 0, _bottomHandle, 0f);
			AddHandlePart("HandleRight", new Vector3(hOff, y, 0.012f), new Vector3(hseg, hw, 0.03f), HandleMode.MoveX, 1, _bottomHandle, hOff);
		}

		/// <summary>
		/// One handle part: a bar (moves the board along it; arrow and grip ridges on its face)
		/// or a round knob (turns the board about the axis through it; the axis and a curved arrow on its face).
		/// </summary>
		private void AddHandlePart(string name, Vector3 pos, Vector3 size, HandleMode mode, int dir, List<BoardButton> group, float offX)
		{
			float u = _ui;
			bool knob = mode == HandleMode.Yaw || mode == HandleMode.Pitch;
			GameObject root = new GameObject(name);
			root.transform.SetParent(transform, false);
			root.transform.localPosition = pos;
			GameObject body;
			Vector3 pointSize;
			List<Vector3> v = new List<Vector3>();
			List<Color> c = new List<Color>();
			List<int> t = new List<int>();
			Mesh deco;
			if (knob)
			{
				// same shape as the bars, lighter, with a square in the middle
				body = GameObject.CreatePrimitive(PrimitiveType.Cube);
				body.name = name + "Knob";
				Collider col = body.GetComponent<Collider>();
				if (col != null) DestroyImmediate(col);
				body.transform.SetParent(root.transform, false);
				body.transform.localPosition = Vector3.zero;
				body.transform.localScale = size;
				pointSize = Vector3.one;
				float sq = Mathf.Min(size.x, size.y) * 0.25f;
				Color sc = new Color(0.10f, 0.11f, 0.10f, 0.92f);
				AddQuad(v, c, t, -sq, -sq, sq, sq, sc, sc, sc, sc);
				deco = Own(new Mesh());
				ApplyMesh(deco, v, c, t);
			}
			else
			{
				body = GameObject.CreatePrimitive(PrimitiveType.Cube);
				body.name = name + "Bar";
				Collider col = body.GetComponent<Collider>();
				if (col != null) DestroyImmediate(col);
				body.transform.SetParent(root.transform, false);
				body.transform.localPosition = Vector3.zero;
				body.transform.localScale = size;
				pointSize = Vector3.one;
				// arrow in the middle, grip ridges toward the outer end
				bool vertical = size.y > size.x;
				float along = vertical ? size.y : size.x, across = vertical ? size.x : size.y;
				AddArrow(v, c, t, Vector2.zero, across * 0.55f, across * 0.42f, dir, new Color(0.90f, 0.91f, 0.88f, 0.95f));
				float sign = dir == 0 || dir == 1 ? 1f : -1f;
				Color ridge = new Color(0f, 0f, 0f, 0.45f);
				for (int k = 0; k < (along > 0.08f * u ? 3 : 0); k++)
				{
					float a = sign * (along / 2f - 0.012f * u - k * 0.008f * u);
					float hwR = across * 0.30f, th = 0.0022f * u;
					if (vertical) AddQuad(v, c, t, -hwR, a - th / 2f, hwR, a + th / 2f, ridge, ridge, ridge, ridge);
					else AddQuad(v, c, t, a - th / 2f, -hwR, a + th / 2f, hwR, ridge, ridge, ridge, ridge);
				}
				deco = Own(new Mesh());
				ApplyMesh(deco, v, c, t);
			}
			MeshRenderer mr = body.GetComponent<MeshRenderer>();
			mr.sharedMaterial = knob ? _matHandleKnob : _matHandle;
			mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			MakeMeshObject(name + "Face", root.transform, new Vector3(0f, 0f, -size.z / 2f - 0.0015f), deco, _matIcon);
			BoardButton b = new BoardButton
			{
				Name = name, LocalPos = new Vector3(pos.x, pos.y, -0.002f), Size = new Vector2(size.x, size.y),
				Renderer = mr, IsHandle = true, Mode = mode, Root = root.transform,
				Normal = knob ? _matHandleKnob : _matHandle, HoverMat = knob ? _matHandleKnobHover : _matHandleHover, LockedMat = _matHandleLocked
			};
			_handles.Add(b);
			if (group != null) group.Add(b);
			if (group == _bottomHandle) _bottomHandleOff.Add(offX);
			AddPointable(body, BoardPointable.PointKind.Handle, b, pointSize);
		}

		// ---------- buttons ----------

		private BoardButton AddButton(string label, Vector3 localPos, Vector2 size, Action onPress)
		{
			return AddButton(label, localPos, size, onPress, 0, null);
		}

		/// <summary>layer 0 = board, 1 = drop-down list, 2 = window. Buttons of layers 1/2 are drawn on top and live under "parent".</summary>
		private BoardButton AddButton(string label, Vector3 localPos, Vector2 size, Action onPress, int layer, Transform parent)
		{
			bool top = layer > 0;
			GameObject q = MakeButtonBody("Button_" + label, localPos, size, top ? _matDlgButton : _matButton, true);
			TextMesh tm = MakeText("Label_" + label, localPos + new Vector3(0f, 0f, -0.002f), 0.0028f * (_labelUi > 0f ? _labelUi : _ui), TextAnchor.MiddleCenter);
			tm.text = label;
			tm.fontStyle = FontStyle.Bold;
			if (top) tm.GetComponent<MeshRenderer>().sharedMaterial = _dlgTextMat;
			if (parent != null)
			{
				q.transform.SetParent(parent, true);
				tm.transform.SetParent(parent, true);
			}
			BoardButton b = new BoardButton
			{
				Name = label, LocalPos = localPos, Size = size, Renderer = q.GetComponent<MeshRenderer>(), OnPress = onPress,
				Layer = layer, Label = tm,
				Normal = top ? _matDlgButton : _matButton,
				HoverMat = top ? _matDlgButtonHover : _matButtonHover,
				LitMat = top ? _matDlgButtonLit : _matButtonLit
			};
			_buttons.Add(b);
			AddPointable(q, BoardPointable.PointKind.Button, b);
			return b;
		}

		/// <summary>Larger hit area (pointer and touch) than the drawn button, e.g. out to the surrounding frame.</summary>
		private void SetHitPad(BoardButton b, float pad)
		{
			b.Pad = pad;
			BoxCollider bc = b.Renderer != null ? b.Renderer.GetComponent<BoxCollider>() : null;
			if (bc != null) bc.size = new Vector3(1f + 2f * pad / Mathf.Max(1e-4f, b.Size.x), 1f + 2f * pad / Mathf.Max(1e-4f, b.Size.y), bc.size.z);
		}

		/// <summary>Can this button be used now? While a window is open, only its own buttons.</summary>
		private bool Usable(BoardButton b)
		{
			if (b.Disabled) return false;
			if (b.Renderer == null || !b.Renderer.gameObject.activeInHierarchy) return false; // e.g. on the folded-away panel
			if (b.IsHandle) return _modal == ModalKind.None;
			return _modal != ModalKind.None ? b.Layer == 2 : b.Layer < 2;
		}

		// ---------- side panel shown / hidden ----------

		/// <summary>Show or hide the right panel and move what sits on the board's right edge.</summary>
		private void ApplyPanelLayout()
		{
			if (_panelRoot != null) _panelRoot.SetActive(_panelOpen);
			float u = _ui;
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			float hx = trayR + 0.03f * u / 2f + 0.006f * u;
			foreach (BoardButton b in _rightHandle) SetHandleX(b, hx);
			float cx = (_trayL + trayR) / 2f;
			for (int i = 0; i < _bottomHandle.Count; i++) SetHandleX(_bottomHandle[i], cx + _bottomHandleOff[i]);
			if (_pageBarRoot != null)
			{
				// page bar: centered on the board
				float dx = cx - _pageBarRoot.transform.localPosition.x;
				if (Mathf.Abs(dx) > 1e-6f)
				{
					_pageBarRoot.transform.localPosition += new Vector3(dx, 0f, 0f);
					foreach (BoardButton b in _pageBarButtons) b.LocalPos += new Vector3(dx, 0f, 0f);
				}
			}
			if (_panelButton != null)
			{
				float cs = _panelButton.Size.x;
				Vector3 p = new Vector3(trayR + 0.006f * u + cs / 2f, _headMidY, -0.002f);
				_panelButton.LocalPos = p;
				_panelButton.Renderer.transform.localPosition = p;
				_panelButton.Label.transform.localPosition = p + new Vector3(0f, 0f, -0.002f);
				if (_panelIcon != null) _panelIcon.sharedMesh = _panelOpen ? _arrowLeft : _arrowRight;
				BoardButton[] under = { _resetButton, _lockButton };
				for (int i = 0; i < under.Length; i++)
				{
					if (under[i] == null) continue;
					Vector3 rp = p + new Vector3(0f, -(cs + 0.014f * u) * (i + 1), 0f);
					under[i].LocalPos = rp;
					under[i].Renderer.transform.localPosition = rp;
					under[i].Label.transform.localPosition = rp + new Vector3(0f, 0f, -0.002f);
				}
			}
			if (_boltsGridRight != null) _boltsGridRight.SetActive(!_panelOpen);
			if (!_panelOpen) CloseDropdown();
		}

		private static void SetHandleX(BoardButton b, float x)
		{
			b.LocalPos = new Vector3(x, b.LocalPos.y, b.LocalPos.z);
			Transform t = b.Root != null ? b.Root : b.Renderer.transform;
			t.localPosition = new Vector3(x, t.localPosition.y, t.localPosition.z);
			if (b.Label != null) b.Label.transform.localPosition = new Vector3(x, b.Label.transform.localPosition.y, b.Label.transform.localPosition.z);
		}

		private void TogglePanel()
		{
			_panelOpen = !_panelOpen;
			Data.PanelClosed = !_panelOpen;
			MarkDirty(5f);
			ApplyPanelLayout();
		}

		// ---------- page and set labels ----------

		private void UpdateTexts()
		{
			if (_pageText != null)
				_pageText.text = "<size=44><color=#" + ColorUtility.ToHtmlStringRGB(_pal.Muted) + ">PAGE</color></size>  " + (_pageIndex + 1) + " / " + Group.Pages.Count;
			if (_groupButton != null && _groupButton.Label != null) _groupButton.Label.text = GroupLabel();
		}

		private string GroupLabel()
		{
			return _groupIndex < Data.Groups.Count ? Group.Name : "?";
		}

		// ---------- angle and lock ----------

		/// <summary>Stand the board upright (tilt only; its left / right turn stays), about the tilt knobs (where the tilt is changed).</summary>
		private void ResetAngle()
		{
			if (_controlsLocked)
			{
				Flash(L("Locked", "ロック中です"));
				return;
			}
			Vector3 pivot = BottomCenterLocal();
			foreach (BoardButton b in _handles)
				if (b.Mode == HandleMode.Pitch && b.Root != null) { pivot = b.Root.localPosition; break; }
			Vector3 c = transform.TransformPoint(pivot);
			transform.rotation = Quaternion.LookRotation(FlatForward(), Vector3.up);
			transform.position += c - transform.TransformPoint(pivot);
			SaveBoardPlace();
			UpdateTablePose();
			Flash(L("Upright", "まっすぐに戻しました"));
		}

		private void ToggleControlLock()
		{
			SetControlLock(!_controlsLocked);
			Flash(_controlsLocked ? L("Locked", "ロックしました") : L("Unlocked", "ロックを解除しました"));
		}

		private void SetControlLock(bool on)
		{
			_controlsLocked = on;
			if (on) EndAllDrags();
			if (_lockButton != null)
			{
				_lockButton.Lit = on;
				ApplyHints();
			}
			if (_lockIcon != null) _lockIcon.sharedMesh = on ? _lockClosed : _lockOpen;
		}

		/// <summary>Middle of the board's bottom edge (with the side panel), board-local.</summary>
		private Vector3 BottomCenterLocal()
		{
			float trayR = _panelOpen ? _trayPanelR : _trayGridR;
			return new Vector3((_trayL + trayR) / 2f, _trayBot, 0f);
		}
	}
}
