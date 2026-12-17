namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Applies Git delta instructions (as used by OFS_DELTA/REF_DELTA pack objects).
  /// </summary>
  internal static class AfsGitDelta {

    public static byte[] Apply(byte[] baseData, byte[] delta) {

      int position = 0;

      long sourceSize = ReadSize(delta, ref position);
      if (sourceSize != baseData.Length) {
        throw new AfsGitProtocolException("Invalid delta (base size mismatch).");
      }

      long targetSize = ReadSize(delta, ref position);
      byte[] target = new byte[targetSize];
      int targetPosition = 0;

      while (position < delta.Length) {

        int command = delta[position];
        position++;

        if ((command & 0x80) != 0) {

          int copyOffset = 0;
          int copySize = 0;

          if ((command & 0x01) != 0) { copyOffset |= delta[position++]; }
          if ((command & 0x02) != 0) { copyOffset |= delta[position++] << 8; }
          if ((command & 0x04) != 0) { copyOffset |= delta[position++] << 16; }
          if ((command & 0x08) != 0) { copyOffset |= delta[position++] << 24; }
          if ((command & 0x10) != 0) { copySize |= delta[position++]; }
          if ((command & 0x20) != 0) { copySize |= delta[position++] << 8; }
          if ((command & 0x40) != 0) { copySize |= delta[position++] << 16; }

          if (copySize == 0) {
            copySize = 0x10000;
          }

          if (copyOffset < 0 || copyOffset + copySize > baseData.Length || targetPosition + copySize > target.Length) {
            throw new AfsGitProtocolException("Invalid delta (copy out of range).");
          }

          Buffer.BlockCopy(baseData, copyOffset, target, targetPosition, copySize);
          targetPosition += copySize;
        } else if (command != 0) {

          if (position + command > delta.Length || targetPosition + command > target.Length) {
            throw new AfsGitProtocolException("Invalid delta (insert out of range).");
          }

          Buffer.BlockCopy(delta, position, target, targetPosition, command);
          position += command;
          targetPosition += command;
        } else {
          throw new AfsGitProtocolException("Invalid delta (reserved command).");
        }

      }

      if (targetPosition != target.Length) {
        throw new AfsGitProtocolException("Invalid delta (target size mismatch).");
      }

      return target;
    }

    private static long ReadSize(byte[] delta, ref int position) {

      long size = 0;
      int shift = 0;
      int current;

      do {

        if (position >= delta.Length) {
          throw new AfsGitProtocolException("Invalid delta (truncated header).");
        }

        current = delta[position];
        position++;
        size |= ((long)(current & 0x7F)) << shift;
        shift += 7;
      } while ((current & 0x80) != 0);

      return size;
    }

  }

}
