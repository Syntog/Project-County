const test = require('node:test');
const assert = require('node:assert/strict');
const { inflateSync, crc32 } = require('node:zlib');
const { heightPng, rawHeight } = require('./export.js');

const map = {
  width: 5, height: 2,
  elevation: Float32Array.of(-2000, -1024, -1023.875, -0.125, 0, 0.0625, 1.55, 120, 7167.875, 9000)
};
const expected = [0, 0, 1, 8191, 8192, 8193, 8204, 9152, 65535, 65535];

test('RAW retains north-first rows and stores clamped little-endian samples', () => {
  const bytes = rawHeight(map);
  assert.ok(bytes instanceof Uint8Array);
  assert.equal(bytes.length, expected.length * 2);
  const raw = Buffer.from(bytes);
  assert.deepEqual(expected.map((_, i) => raw.readUInt16LE(i * 2)), expected);
});

test('16-bit grayscale PNG round-trips the same elevations with valid checksums', async () => {
  const bytes = await heightPng(map);
  assert.ok(bytes instanceof Uint8Array);
  const png = Buffer.from(bytes);
  assert.equal(png.subarray(0, 8).toString('hex'), '89504e470d0a1a0a');
  let cursor = 8;
  function readChunk(type) {
    const length = png.readUInt32BE(cursor);
    const start = cursor + 4;
    const end = start + 4 + length;
    assert.equal(png.toString('ascii', start, start + 4), type);
    assert.equal(crc32(png.subarray(start, end)), png.readUInt32BE(end));
    cursor = end + 4;
    return png.subarray(start + 4, end);
  }
  const header = readChunk('IHDR');
  assert.equal(header.readUInt32BE(0), map.width);
  assert.equal(header.readUInt32BE(4), map.height);
  assert.deepEqual([...header.subarray(8)], [16, 0, 0, 0, 0]);
  const rows = inflateSync(readChunk('IDAT'));
  const decoded = [];
  let offset = 0;
  for (let y = 0; y < map.height; y++) {
    assert.equal(rows[offset++], 0);
    for (let x = 0; x < map.width; x++, offset += 2) decoded.push(rows.readUInt16BE(offset));
  }
  assert.equal(offset, rows.length);
  assert.deepEqual(decoded, expected);
  assert.equal(readChunk('IEND').length, 0);
  assert.equal(cursor, png.length);
});

test('malformed maps fail before exporting corrupt data', async () => {
  for (const bad of [
    { ...map, height: 0 },
    { ...map, width: 2.5 },
    { ...map, width: 3 },
    { width: 1, height: 1, elevation: Float32Array.of(NaN) }
  ]) {
    assert.throws(() => rawHeight(bad), RangeError);
    await assert.rejects(heightPng(bad), RangeError);
  }
});
