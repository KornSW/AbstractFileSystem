namespace System.IO.Abstraction.Git {

  /// <summary>
  /// A small managed zlib/deflate decoder (RFC 1950/1951, modeled after 'puff' by Mark Adler).
  /// In contrast to 'ZLibStream' it reports the exact number of consumed input bytes - this is required
  /// to find the start of the next object within a pack file (pack objects have no compressed length).
  /// </summary>
  internal class AfsGitInflater {

    private const int _MaxBits = 15;

    private static readonly short[] _LengthBase = new short[] {
      3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258
    };

    private static readonly short[] _LengthExtra = new short[] {
      0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0
    };

    private static readonly short[] _DistanceBase = new short[] {
      1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073,
      4097, 6145, 8193, 12289, 16385, 24577
    };

    private static readonly short[] _DistanceExtra = new short[] {
      0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13
    };

    private static readonly byte[] _CodeLengthOrder = new byte[] {
      16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15
    };

    private static readonly Huffman _FixedLengthCode = BuildFixedLengthCode();
    private static readonly Huffman _FixedDistanceCode = BuildFixedDistanceCode();

    private byte[] _Input;
    private int _InputPosition;
    private int _InputEnd;
    private int _BitBuffer;
    private int _BitCount;

    private byte[] _Output;
    private int _OutputLength;

    private class Huffman {

      private short[] _Count;
      private short[] _Symbol;

      public Huffman(int maxSymbols) {
        _Count = new short[_MaxBits + 1];
        _Symbol = new short[maxSymbols];
      }

      public short[] Count {
        get {
          return _Count;
        }
      }

      public short[] Symbol {
        get {
          return _Symbol;
        }
      }

    }

    private AfsGitInflater(byte[] input, int offset, int end, int expectedSize) {

      _Input = input;
      _InputPosition = offset;
      _InputEnd = end;

      if (expectedSize < 16) {
        expectedSize = 16;
      }

      _Output = new byte[expectedSize];
    }

    /// <summary>
    /// Inflates a zlib stream, which starts at the given offset.
    /// </summary>
    /// <param name="input">The buffer containing the compressed data.</param>
    /// <param name="offset">The start of the zlib stream (header).</param>
    /// <param name="expectedSize">The expected size of the inflated data (used as initial buffer size).</param>
    /// <param name="consumedBytes">The number of bytes of the zlib stream (including header and checksum).</param>
    public static byte[] InflateZlib(byte[] input, int offset, int expectedSize, out int consumedBytes) {

      if (offset + 2 > input.Length) {
        throw new AfsGitProtocolException("Unexpected end of compressed data.");
      }

      int cmf = input[offset];
      int flg = input[offset + 1];

      if ((cmf & 0x0F) != 8 || ((cmf << 8) + flg) % 31 != 0 || (flg & 0x20) != 0) {
        throw new AfsGitProtocolException("Invalid zlib header within pack data.");
      }

      AfsGitInflater inflater = new AfsGitInflater(input, offset + 2, input.Length, expectedSize);
      inflater.InflateBlocks();

      // the checksum (adler32, 4 bytes) follows on the next byte boundary
      int end = inflater._InputPosition + 4;
      if (end > input.Length) {
        throw new AfsGitProtocolException("Unexpected end of compressed data.");
      }

      consumedBytes = end - offset;

      byte[] result = inflater._Output;
      if (result.Length != inflater._OutputLength) {
        Array.Resize(ref result, inflater._OutputLength);
      }

      return result;
    }

    private void InflateBlocks() {

      bool isLastBlock = false;
      while (!isLastBlock) {

        isLastBlock = (this.ReadBits(1) == 1);
        int blockType = this.ReadBits(2);

        if (blockType == 0) {
          this.InflateStoredBlock();
        } else if (blockType == 1) {
          this.InflateCodes(_FixedLengthCode, _FixedDistanceCode);
        } else if (blockType == 2) {
          this.InflateDynamicBlock();
        } else {
          throw new AfsGitProtocolException("Invalid deflate block type.");
        }

      }

    }

    #region " bit input & output "

    private int ReadBits(int count) {

      int value = _BitBuffer;
      while (_BitCount < count) {

        if (_InputPosition >= _InputEnd) {
          throw new AfsGitProtocolException("Unexpected end of compressed data.");
        }

        value |= (_Input[_InputPosition] << _BitCount);
        _InputPosition++;
        _BitCount += 8;
      }

      _BitBuffer = (value >> count);
      _BitCount -= count;

      return (value & ((1 << count) - 1));
    }

    private void EnsureOutputCapacity(int additionalBytes) {

      int required = _OutputLength + additionalBytes;
      if (required <= _Output.Length) {
        return;
      }

      int newSize = _Output.Length * 2;
      if (newSize < required) {
        newSize = required;
      }

      Array.Resize(ref _Output, newSize);
    }

    #endregion

    #region " blocks "

    private void InflateStoredBlock() {

      // discard the remaining bits of the current byte
      _BitBuffer = 0;
      _BitCount = 0;

      if (_InputPosition + 4 > _InputEnd) {
        throw new AfsGitProtocolException("Unexpected end of compressed data.");
      }

      int length = _Input[_InputPosition] | (_Input[_InputPosition + 1] << 8);
      int complement = _Input[_InputPosition + 2] | (_Input[_InputPosition + 3] << 8);
      _InputPosition += 4;

      if (length != (~complement & 0xFFFF)) {
        throw new AfsGitProtocolException("Invalid stored deflate block.");
      }

      if (_InputPosition + length > _InputEnd) {
        throw new AfsGitProtocolException("Unexpected end of compressed data.");
      }

      this.EnsureOutputCapacity(length);
      Buffer.BlockCopy(_Input, _InputPosition, _Output, _OutputLength, length);
      _OutputLength += length;
      _InputPosition += length;
    }

    private void InflateDynamicBlock() {

      int lengthCount = this.ReadBits(5) + 257;
      int distanceCount = this.ReadBits(5) + 1;
      int codeLengthCount = this.ReadBits(4) + 4;

      if (lengthCount > 286 || distanceCount > 30) {
        throw new AfsGitProtocolException("Invalid dynamic deflate block (bad counts).");
      }

      short[] lengths = new short[320];

      for (int i = 0; i < codeLengthCount; i++) {
        lengths[_CodeLengthOrder[i]] = (short)this.ReadBits(3);
      }

      Huffman codeLengthCode = new Huffman(19);
      Construct(codeLengthCode, lengths, 0, 19);

      int index = 0;
      while (index < lengthCount + distanceCount) {

        int symbol = this.Decode(codeLengthCode);

        if (symbol < 16) {
          lengths[index] = (short)symbol;
          index++;
          continue;
        }

        short repeatedLength = 0;
        int repeat;

        if (symbol == 16) {

          if (index == 0) {
            throw new AfsGitProtocolException("Invalid dynamic deflate block (repeat without length).");
          }

          repeatedLength = lengths[index - 1];
          repeat = 3 + this.ReadBits(2);
        } else if (symbol == 17) {
          repeat = 3 + this.ReadBits(3);
        } else {
          repeat = 11 + this.ReadBits(7);
        }

        if (index + repeat > lengthCount + distanceCount) {
          throw new AfsGitProtocolException("Invalid dynamic deflate block (too many lengths).");
        }

        for (int i = 0; i < repeat; i++) {
          lengths[index] = repeatedLength;
          index++;
        }

      }

      if (lengths[256] == 0) {
        throw new AfsGitProtocolException("Invalid dynamic deflate block (missing end-of-block code).");
      }

      Huffman lengthCode = new Huffman(286);
      Construct(lengthCode, lengths, 0, lengthCount);

      Huffman distanceCode = new Huffman(30);
      Construct(distanceCode, lengths, lengthCount, distanceCount);

      this.InflateCodes(lengthCode, distanceCode);
    }

    private void InflateCodes(Huffman lengthCode, Huffman distanceCode) {

      while (true) {

        int symbol = this.Decode(lengthCode);

        if (symbol < 256) {
          this.EnsureOutputCapacity(1);
          _Output[_OutputLength] = (byte)symbol;
          _OutputLength++;
          continue;
        }

        if (symbol == 256) {
          return;
        }

        symbol -= 257;
        if (symbol >= 29) {
          throw new AfsGitProtocolException("Invalid deflate length symbol.");
        }

        int length = _LengthBase[symbol] + this.ReadBits(_LengthExtra[symbol]);

        int distanceSymbol = this.Decode(distanceCode);
        if (distanceSymbol >= 30) {
          throw new AfsGitProtocolException("Invalid deflate distance symbol.");
        }

        int distance = _DistanceBase[distanceSymbol] + this.ReadBits(_DistanceExtra[distanceSymbol]);
        if (distance > _OutputLength) {
          throw new AfsGitProtocolException("Invalid deflate distance (too far back).");
        }

        this.EnsureOutputCapacity(length);

        // byte wise, because source and target may overlap
        int source = _OutputLength - distance;
        for (int i = 0; i < length; i++) {
          _Output[_OutputLength] = _Output[source + i];
          _OutputLength++;
        }

      }

    }

    #endregion

    #region " huffman "

    private int Decode(Huffman code) {

      int bits = 0;
      int first = 0;
      int index = 0;

      for (int length = 1; length <= _MaxBits; length++) {

        bits |= this.ReadBits(1);

        int count = code.Count[length];
        if (bits - count < first) {
          return code.Symbol[index + (bits - first)];
        }

        index += count;
        first += count;
        first <<= 1;
        bits <<= 1;
      }

      throw new AfsGitProtocolException("Invalid deflate huffman code.");
    }

    private static void Construct(Huffman code, short[] lengths, int offset, int count) {

      for (int length = 0; length <= _MaxBits; length++) {
        code.Count[length] = 0;
      }

      for (int symbol = 0; symbol < count; symbol++) {
        code.Count[lengths[offset + symbol]]++;
      }

      short[] offsets = new short[_MaxBits + 1];
      for (int length = 1; length < _MaxBits; length++) {
        offsets[length + 1] = (short)(offsets[length] + code.Count[length]);
      }

      for (int symbol = 0; symbol < count; symbol++) {

        short length = lengths[offset + symbol];
        if (length != 0) {
          code.Symbol[offsets[length]] = (short)symbol;
          offsets[length]++;
        }

      }

    }

    private static Huffman BuildFixedLengthCode() {

      short[] lengths = new short[288];
      for (int symbol = 0; symbol < 144; symbol++) {
        lengths[symbol] = 8;
      }
      for (int symbol = 144; symbol < 256; symbol++) {
        lengths[symbol] = 9;
      }
      for (int symbol = 256; symbol < 280; symbol++) {
        lengths[symbol] = 7;
      }
      for (int symbol = 280; symbol < 288; symbol++) {
        lengths[symbol] = 8;
      }

      Huffman lengthCode = new Huffman(288);
      Construct(lengthCode, lengths, 0, 288);

      return lengthCode;
    }

    private static Huffman BuildFixedDistanceCode() {

      short[] distanceLengths = new short[30];
      for (int symbol = 0; symbol < 30; symbol++) {
        distanceLengths[symbol] = 5;
      }

      Huffman distanceCode = new Huffman(30);
      Construct(distanceCode, distanceLengths, 0, 30);

      return distanceCode;
    }

    #endregion

  }

}
