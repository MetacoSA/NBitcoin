using System;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;

namespace NBitcoin.Altcoins
{
    /// <summary>
    /// Classic TRI version/time/inputs/outputs/locktime transaction.
    /// All NBitcoin Money values here represent raw TRI atomic units.
    /// </summary>
    public sealed class TrianglesTransaction : Transaction
    {
        public uint Time { get; set; } = Utils.DateTimeToUnixTime(DateTime.UtcNow);
        public override ConsensusFactory GetConsensusFactory() => TrianglesConsensusFactory.Instance;

        public bool IsCoinStake => Inputs.Count > 0 && !Inputs[0].PrevOut.IsNull &&
            Outputs.Count >= 2 && Outputs[0].Value.Satoshi == 0 &&
            Outputs[0].ScriptPubKey.Length == 0;

        public static TrianglesTransaction Parse(string hex)
        {
            if (hex == null) throw new ArgumentNullException(nameof(hex));
            var tx = new TrianglesTransaction();
            tx.FromBytes(Encoders.Hex.DecodeData(hex));
            return tx;
        }

        public static Money FromTri(decimal amount) => Money.Satoshis(Triangles.AmountToAtomicUnits(amount));
        public static decimal ToTri(Money atomicUnits) =>
            Triangles.AtomicUnitsToAmount(atomicUnits.Satoshi);

        public decimal FeeInTri(TxOut[] spentOutputs)
        {
            if (spentOutputs == null || spentOutputs.Length != Inputs.Count || IsCoinBase || IsCoinStake)
                throw new ArgumentException("Ordinary transaction and all ordered spent outputs required.", nameof(spentOutputs));
            long input = 0, output = 0;
            foreach (var previous in spentOutputs)
            {
                var amount = previous.Value.Satoshi;
                Triangles.AtomicUnitsToAmount(amount);
                input = checked(input + amount);
                Triangles.AtomicUnitsToAmount(input);
            }
            foreach (var current in Outputs)
            {
                var amount = current.Value.Satoshi;
                Triangles.AtomicUnitsToAmount(amount);
                output = checked(output + amount);
                Triangles.AtomicUnitsToAmount(output);
            }
            return Triangles.AtomicUnitsToAmount(input - output);
        }

        public override TransactionCheckResult Check()
        {
            var result = base.Check();
            if (result != TransactionCheckResult.Success) return result;
            long total = 0;
            foreach (var output in Outputs)
            {
                long value = output.Value.Satoshi;
                if (value > Triangles.MaxAtomicUnits) return TransactionCheckResult.OutputTooLarge;
                if (value > Triangles.MaxAtomicUnits - total) return TransactionCheckResult.OutputTotalTooLarge;
                total += value;
            }
            return TransactionCheckResult.Success;
        }

        public override void ReadWrite(BitcoinStream stream)
        {
            if (stream.Serializing && HasWitness)
                throw new NotSupportedException("Classic TRI does not serialize witness transactions.");
            stream.ReadWrite(ref nVersion);
            uint time = Time;
            stream.ReadWrite(ref time);
            Time = time;
            stream.ReadWrite(ref vin);
            vin.Transaction = this;
            stream.ReadWrite(ref vout);
            vout.Transaction = this;
            stream.ReadWriteStruct(ref nLockTime);
        }

        public override uint256 GetSignatureHashTaproot(PrecomputedTransactionData cache, TaprootExecutionData executionData)
            => throw new NotSupportedException("Classic TRI has no Taproot.");

        public override uint256 GetSignatureHash(Script scriptCode, int nIn, SigHash nHashType,
            TxOut spentOutput, HashVersion sigversion, PrecomputedTransactionData precomputedTransactionData)
        {
            if (sigversion != HashVersion.Original)
                throw new NotSupportedException("Classic TRI only uses legacy signature hashes.");
            bool fAnyoneCanPay = (nHashType & SigHash.AnyoneCanPay) != 0;
			bool fHashSingle = ((byte)nHashType & 0x1f) == (byte)SigHash.Single;
			bool fHashNone = ((byte)nHashType & 0x1f) == (byte)SigHash.None;

			if (nIn < 0 || nIn >= Inputs.Count)
			{
				return uint256.One;
			}
			if (fHashSingle)
			{
				if (nIn >= Outputs.Count)
				{
					return uint256.One;
				}
			}

			var stream = CreateHashWriter(sigversion);
			stream.ReadWrite(Version);
			stream.ReadWrite(Time);
			uint nInputs = (uint)(fAnyoneCanPay ? 1 : Inputs.Count);
			stream.ReadWriteAsVarInt(ref nInputs);
			for (int nInput = 0; nInput < nInputs; nInput++)
			{
				if (fAnyoneCanPay)
					nInput = nIn;
				stream.ReadWrite(Inputs[nInput].PrevOut);
				if (nInput != nIn)
				{
					stream.ReadWrite(Script.Empty);
				}
				else
				{
					WriteScriptCode(stream, scriptCode);
				}

				if (nInput != nIn && (fHashSingle || fHashNone))
					stream.ReadWrite((uint)0);
				else
					stream.ReadWrite((uint)Inputs[nInput].Sequence);
			}

			uint nOutputs = (uint)(fHashNone ? 0 : (fHashSingle ? nIn + 1 : Outputs.Count));
			stream.ReadWriteAsVarInt(ref nOutputs);
			for (int nOutput = 0; nOutput < nOutputs; nOutput++)
			{
				if (fHashSingle && nOutput != nIn)
				{
					this.Outputs.CreateNewTxOut().ReadWrite(stream);
				}
				else
				{
					Outputs[nOutput].ReadWrite(stream);
				}
			}

			stream.ReadWriteStruct(LockTime);
			stream.ReadWrite((uint)nHashType);
			return GetHash(stream);
		}

		private static void WriteScriptCode(BitcoinStream stream, Script scriptCode)
		{
			int nCodeSeparators = 0;
			var reader = scriptCode.CreateReader();
			OpcodeType opcode;
			while (reader.TryReadOpCode(out opcode))
			{
				if (opcode == OpcodeType.OP_CODESEPARATOR)
					nCodeSeparators++;
			}

			uint n = (uint)(scriptCode.Length - nCodeSeparators);
			stream.ReadWriteAsVarInt(ref n);

			reader = scriptCode.CreateReader();
			int itBegin = 0;
			while (reader.TryReadOpCode(out opcode))
			{
				if (opcode == OpcodeType.OP_CODESEPARATOR)
				{
					stream.Inner.Write(scriptCode.ToBytes(true), itBegin, (int)(reader.Inner.Position - itBegin - 1));
					itBegin = (int)reader.Inner.Position;
				}
			}

			if (itBegin != scriptCode.Length)
				stream.Inner.Write(scriptCode.ToBytes(true), itBegin, (int)(reader.Inner.Position - itBegin));
		}

		
        private static uint256 GetHash(BitcoinStream stream)
        {
            var hash = ((HashStreamBase)stream.Inner).GetHash();
            stream.Inner.Dispose();
            return hash;
        }
    }
}
