using FistVR;

namespace StashBoard
{
	/// <summary>
	/// Makes a part of the board work with the game's own UI pointer (the same laser used by the item spawner and vendors).
	/// The hand raycasts against colliders on its pointing layers and calls OnPoint every frame while pointing at one.
	/// </summary>
	public class BoardPointable : FVRPointable
	{
		public enum PointKind { Surface, Button, Handle, Slot }

		public Board Owner;
		public PointKind Kind;
		public object Target; // the board button, or the stash entry of a slot

		public override void OnPoint(FVRViveHand hand)
		{
			// On the grid while not used there (POINTER = HOLD B / Y, or the hand right at a grid): nothing happens, its beam is
			// hidden after the hand's update (Board.AfterHandUpdate)
			if (Board.GamePointerOff(hand, this)) return;
			base.OnPoint(hand);
			if (Owner != null) Owner.OnPointed(this, hand);
		}

		public override void EndPoint(FVRViveHand hand)
		{
			base.EndPoint(hand);
			if (Owner != null) Owner.OnPointEnded(this, hand);
		}
	}
}
