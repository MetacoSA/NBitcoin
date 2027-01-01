#if !NO_RECORDS
#nullable enable
using System.Collections.Generic;
using static NBitcoin.WalletPolicies.MiniscriptNode;

namespace NBitcoin.WalletPolicies.Visitors;

internal class ExtractTemplateVisitor : MiniscriptRewriterVisitor
{
	readonly Dictionary<string, int> indexes = new();
	public List<HDKeyNode> HDKeys { get; } = new();
	public override MiniscriptNode Visit(MiniscriptNode node)
	{
		if (node is MultipathNode { Target: HDKeyNode { } hdKey } mpi)
		{
			// BIP388 key information vector has no duplicates, a repeated key reuses its placeholder.
			var id = hdKey.ToString();
			if (!indexes.TryGetValue(id, out var index))
			{
				index = HDKeys.Count;
				indexes.Add(id, index);
				HDKeys.Add(hdKey);
			}
			var target = new Parameter("@" + index, new ParameterRequirement.HDKey());
			return mpi with { Target = target };
		}
		return base.Visit(node);
	}
}
internal class MultipathUsageVisitor : MiniscriptRewriterVisitor
{
	public List<(string Placeholder, int DepositIndex, int ChangeIndex)> Usages { get; } = new();
	public override MiniscriptNode Visit(MiniscriptNode node)
	{
		if (node is MultipathNode { Target: Parameter { } p } mpi)
			Usages.Add((p.Name, mpi.DepositIndex, mpi.ChangeIndex));
		return base.Visit(node);
	}
}
internal class FillTemplateVisitor(HDKeyNode[] Keys) : MiniscriptRewriterVisitor
{
	public override MiniscriptNode Visit(MiniscriptNode node)
	{
		if (node is MultipathNode { Target: Parameter { } p } mpi)
		{
			var index = int.Parse(p.Name[1..].ToString());
			return mpi with { Target = Keys[index] };
		}
		return base.Visit(node);
	}
}
#endif
