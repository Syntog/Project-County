(() => {
  'use strict';

  function encodeHeights({ width, height, elevation }, png) {
    if (![width, height].every(n => Number.isInteger(n) && n > 0 && n <= 0x7fffffff) ||
        elevation?.length !== width * height) {
      throw new RangeError('Expected one elevation per pixel and positive integer dimensions.');
    }

    // Keep north at the top. Code 0 is -1024 m, sea level is 8192, and each step is 1/8 m.
    const bytes = new Uint8Array((width * 2 + (png ? 1 : 0)) * height);
    const view = new DataView(bytes.buffer);
    let offset = 0, sample = 0;
    for (let y = 0; y < height; y++) {
      if (png) bytes[offset++] = 0; // PNG scanline filter "None".
      for (let x = 0; x < width; x++) {
        const meters = elevation[sample++];
        if (!Number.isFinite(meters)) throw new RangeError('Elevations must be finite.');
        const code = Math.max(0, Math.min(65535, Math.round((meters + 1024) * 8)));
        view.setUint16(offset, code, !png); // RAW is little-endian. PNG is big-endian.
        offset += 2;
      }
    }
    return bytes;
  }

  const crcTable = Uint32Array.from({ length: 256 }, (_, value) => {
    for (let i = 0; i < 8; i++) value = (value >>> 1) ^ ((value & 1) ? 0xedb88320 : 0);
    return value;
  });

  async function heightPng(map) {
    const rows = encodeHeights(map, true);
    const header = new Uint8Array(13);
    const fields = new DataView(header.buffer);
    fields.setUint32(0, map.width);
    fields.setUint32(4, map.height);
    header[8] = 16; // Grayscale, default compression and filtering, no interlacing.

    const stream = new Blob([rows]).stream().pipeThrough(new CompressionStream('deflate'));
    const compressed = new Uint8Array(await new Response(stream).arrayBuffer());
    const signature = [137, 80, 78, 71, 13, 10, 26, 10];
    const result = new Uint8Array(signature.length + 3 * 12 + header.length + compressed.length);
    const view = new DataView(result.buffer);
    result.set(signature);
    let offset = signature.length;
    function chunk(type, data) {
      view.setUint32(offset, data.length);
      offset += 4;
      const start = offset;
      for (const letter of type) result[offset++] = letter.charCodeAt(0);
      result.set(data, offset);
      offset += data.length;
      let crc = 0xffffffff;
      for (let i = start; i < offset; i++) crc = crcTable[(crc ^ result[i]) & 255] ^ (crc >>> 8);
      view.setUint32(offset, ~crc);
      offset += 4;
    }
    chunk('IHDR', header);
    chunk('IDAT', compressed);
    chunk('IEND', []);
    return result;
  }

  function rawHeight(map) {
    return encodeHeights(map, false);
  }

  globalThis.CountyExport = { heightPng, rawHeight };
  if (typeof module !== 'undefined' && module.exports) module.exports = globalThis.CountyExport;
})();
