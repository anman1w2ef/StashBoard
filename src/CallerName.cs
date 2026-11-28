namespace System.Runtime.CompilerServices
{
	/// <summary>The game's old .NET has no CallerMemberName; the compiler fills it in when this class exists.</summary>
	[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
	internal sealed class CallerMemberNameAttribute : Attribute { }
}
