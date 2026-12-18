// Generates the two small, original demo models used by the SpinViewer docs page:
//   docs/Lumeo.Docs/wwwroot/models/kettle.glb  (several meshes, nested TRS nodes, a generated PNG texture)
//   docs/Lumeo.Docs/wwwroot/models/gem.gltf    (embedded data: URI buffer, no normals, one TRS node)
// Everything is procedural; nothing is downloaded. Run: node scripts/spin-viewer/make-demo-models.mjs
import { writeFileSync, mkdirSync } from 'node:fs';
import { deflateSync } from 'node:zlib';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const out = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'docs', 'Lumeo.Docs', 'wwwroot', 'models');
mkdirSync(out, { recursive: true });

// ---------------------------------------------------------------- PNG (stripes) without dependencies
function crc32(buf) {
  let c, crc = 0xffffffff;
  for (let n = 0; n < buf.length; n++) {
    c = (crc ^ buf[n]) & 0xff;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    crc = (crc >>> 8) ^ c;
  }
  return (crc ^ 0xffffffff) >>> 0;
}
function chunk(type, data) {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type), data]);
  const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}
function stripesPng(w, h) {
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) {
    raw[y * (w * 3 + 1)] = 0;
    for (let x = 0; x < w; x++) {
      const stripe = Math.floor(x / 8) % 2 === 0;
      const band = y > h * 0.42 && y < h * 0.5;
      let c = stripe ? [236, 228, 210] : [62, 138, 150];
      if (band) c = [214, 120, 64];
      const o = y * (w * 3 + 1) + 1 + x * 3;
      raw[o] = c[0]; raw[o + 1] = c[1]; raw[o + 2] = c[2];
    }
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}

// ---------------------------------------------------------------- geometry builders
const norm = v => { const l = Math.hypot(...v) || 1; return v.map(x => x / l); };

/** Surface of revolution around +Y. profile: [[r, y], ...] from bottom to top. */
function lathe(profile, seg) {
  const pos = [], nrm = [], uv = [], idx = [];
  const n = profile.length;
  const pn = profile.map((p, i) => {
    const a = profile[Math.max(0, i - 1)], b = profile[Math.min(n - 1, i + 1)];
    const dr = b[0] - a[0], dy = b[1] - a[1];
    return norm([dy, -dr]);                       // outward in the (r, y) plane
  });
  for (let i = 0; i < n; i++) {
    for (let j = 0; j <= seg; j++) {
      const t = j / seg * Math.PI * 2, c = Math.cos(t), s = Math.sin(t);
      pos.push(profile[i][0] * s, profile[i][1], profile[i][0] * c);       // t = 0 faces +Z
      nrm.push(pn[i][0] * s, pn[i][1], pn[i][0] * c);
      uv.push(j / seg, 1 - i / (n - 1));
    }
  }
  for (let i = 0; i < n - 1; i++) {
    for (let j = 0; j < seg; j++) {
      const a = i * (seg + 1) + j, b = a + 1, c = a + seg + 1, d = c + 1;
      idx.push(a, b, c, b, d, c);
    }
  }
  return fixWinding({ pos, nrm, uv, idx });
}

function sphere(r, seg = 20, rings = 12) {
  const profile = [];
  for (let i = 0; i <= rings; i++) { const a = -Math.PI / 2 + i / rings * Math.PI; profile.push([Math.max(1e-4, r * Math.cos(a)), r * Math.sin(a)]); }
  return lathe(profile, seg);
}

function frustum(r0, r1, h, seg = 24) {
  return lathe([[1e-4, 0], [r0, 0], [r0, 0.0001], [r1, h], [r1, h + 0.0001], [1e-4, h + 0.0001]], seg);
}

/** Half torus bulging toward -Z, centred at (0, cy, cz): a handle. */
function handle(R, r, cy, cz, segU = 28, segV = 12) {
  const pos = [], nrm = [], idx = [];
  for (let i = 0; i <= segU; i++) {
    const u = -Math.PI / 2 + i / segU * Math.PI;
    const rad = [0, Math.sin(u), -Math.cos(u)];
    for (let j = 0; j <= segV; j++) {
      const v = j / segV * Math.PI * 2;
      const nx = Math.sin(v), ny = rad[1] * Math.cos(v), nz = rad[2] * Math.cos(v);
      pos.push(nx * r, cy + rad[1] * R + ny * r, cz + rad[2] * R + nz * r);
      nrm.push(nx, ny, nz);
    }
  }
  for (let i = 0; i < segU; i++) for (let j = 0; j < segV; j++) {
    const a = i * (segV + 1) + j, b = a + 1, c = a + segV + 1, d = c + 1;
    idx.push(a, b, c, b, d, c);
  }
  return fixWinding({ pos, nrm, uv: null, idx });
}

/** Flip all triangles when the majority points against the vertex normals. */
function fixWinding(m) {
  let score = 0;
  for (let i = 0; i < m.idx.length; i += 3) {
    const [a, b, c] = [m.idx[i], m.idx[i + 1], m.idx[i + 2]];
    const p = k => [m.pos[k * 3], m.pos[k * 3 + 1], m.pos[k * 3 + 2]];
    const pa = p(a), pb = p(b), pc = p(c);
    const u = pb.map((x, k) => x - pa[k]), v = pc.map((x, k) => x - pa[k]);
    const f = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
    const n = [0, 1, 2].map(k => m.nrm[a * 3 + k] + m.nrm[b * 3 + k] + m.nrm[c * 3 + k]);
    score += f[0] * n[0] + f[1] * n[1] + f[2] * n[2] > 0 ? 1 : -1;
  }
  if (score < 0) for (let i = 0; i < m.idx.length; i += 3) { const t = m.idx[i + 1]; m.idx[i + 1] = m.idx[i + 2]; m.idx[i + 2] = t; }
  return m;
}

// ---------------------------------------------------------------- glTF packer
function pack(meshes, materials, nodes, extra = {}) {
  const chunks = []; let off = 0;
  const bufferViews = [], accessors = [];
  const add = (data, target) => {
    const buf = Buffer.from(data.buffer, data.byteOffset, data.byteLength);
    const pad = (4 - (off % 4)) % 4;
    if (pad) { chunks.push(Buffer.alloc(pad)); off += pad; }
    bufferViews.push({ buffer: 0, byteOffset: off, byteLength: buf.length, target });
    chunks.push(buf); off += buf.length;
    return bufferViews.length - 1;
  };
  const gltfMeshes = meshes.map(m => {
    const attrs = {};
    const pos = new Float32Array(m.pos);
    const mn = [Infinity, Infinity, Infinity], mx = [-Infinity, -Infinity, -Infinity];
    for (let i = 0; i < pos.length; i += 3) for (let k = 0; k < 3; k++) { mn[k] = Math.min(mn[k], pos[i + k]); mx[k] = Math.max(mx[k], pos[i + k]); }
    accessors.push({ bufferView: add(pos, 34962), componentType: 5126, count: pos.length / 3, type: 'VEC3', min: mn, max: mx });
    attrs.POSITION = accessors.length - 1;
    if (m.nrm) { accessors.push({ bufferView: add(new Float32Array(m.nrm), 34962), componentType: 5126, count: m.nrm.length / 3, type: 'VEC3' }); attrs.NORMAL = accessors.length - 1; }
    if (m.uv) { accessors.push({ bufferView: add(new Float32Array(m.uv), 34962), componentType: 5126, count: m.uv.length / 2, type: 'VEC2' }); attrs.TEXCOORD_0 = accessors.length - 1; }
    accessors.push({ bufferView: add(new Uint16Array(m.idx), 34963), componentType: 5123, count: m.idx.length, type: 'SCALAR' });
    return { name: m.name, primitives: [{ attributes: attrs, indices: accessors.length - 1, material: m.material }] };
  });
  let images, textures, samplers;
  if (extra.png) {
    const bv = add(new Uint8Array(extra.png), undefined);
    delete bufferViews[bv].target;
    images = [{ bufferView: bv, mimeType: 'image/png' }];
    textures = [{ sampler: 0, source: 0 }];
    samplers = [{ magFilter: 9729, minFilter: 9987, wrapS: 10497, wrapT: 33071 }];
  }
  const bin = Buffer.concat(chunks);
  const json = { asset: { version: '2.0', generator: 'Lumeo SpinViewer demo model script' }, scene: 0, scenes: [{ nodes: extra.roots }], nodes, meshes: gltfMeshes, materials, accessors, bufferViews, buffers: [{ byteLength: bin.length }] };
  if (images) { json.images = images; json.textures = textures; json.samplers = samplers; }
  return { json, bin };
}

function glb({ json, bin }) {
  const j = Buffer.from(JSON.stringify(json));
  const jp = Buffer.concat([j, Buffer.alloc((4 - (j.length % 4)) % 4, 0x20)]);
  const bp = Buffer.concat([bin, Buffer.alloc((4 - (bin.length % 4)) % 4)]);
  const head = Buffer.alloc(12); head.writeUInt32LE(0x46546c67, 0); head.writeUInt32LE(2, 4); head.writeUInt32LE(12 + 8 + jp.length + 8 + bp.length, 8);
  const ch = (len, type) => { const b = Buffer.alloc(8); b.writeUInt32LE(len, 0); b.writeUInt32LE(type, 4); return b; };
  return Buffer.concat([head, ch(jp.length, 0x4e4f534a), jp, ch(bp.length, 0x004e4942), bp]);
}

// ---------------------------------------------------------------- the kettle
const quatX = deg => { const h = deg * Math.PI / 360; return [Math.sin(h), 0, 0, Math.cos(h)]; };
const body = lathe([[1e-4, 0.07], [0.5, 0.07], [0.56, 0.22], [0.555, 0.42], [0.45, 0.62], [0.36, 0.68]], 40);
const baseRing = lathe([[1e-4, 0], [0.5, 0], [0.53, 0.02], [0.53, 0.05], [0.5, 0.075], [1e-4, 0.075]], 40);
const lid = lathe([[0.37, 0.665], [0.37, 0.7], [0.3, 0.745], [0.15, 0.785], [1e-4, 0.8]], 32);
const knob = sphere(0.075, 20, 12);
const spout = frustum(0.1, 0.055, 0.55, 24);
const grip = handle(0.3, 0.042, 0.38, -0.5);
const materials = [
  { name: 'stripes', pbrMetallicRoughness: { baseColorTexture: { index: 0 }, baseColorFactor: [1, 1, 1, 1], metallicFactor: 0.05, roughnessFactor: 0.45 } },
  { name: 'base', pbrMetallicRoughness: { baseColorFactor: [0.16, 0.17, 0.2, 1], metallicFactor: 0.7, roughnessFactor: 0.38 } },
  { name: 'lid', pbrMetallicRoughness: { baseColorFactor: [0.84, 0.47, 0.25, 1], metallicFactor: 0.25, roughnessFactor: 0.42 } },
  { name: 'steel', pbrMetallicRoughness: { baseColorFactor: [0.78, 0.8, 0.82, 1], metallicFactor: 0.9, roughnessFactor: 0.28 } },
  { name: 'grip', pbrMetallicRoughness: { baseColorFactor: [0.1, 0.11, 0.13, 1], metallicFactor: 0, roughnessFactor: 0.55 } },
];
const meshes = [
  { name: 'body', ...body, material: 0 }, { name: 'base', ...baseRing, material: 1 }, { name: 'lid', ...lid, material: 2 },
  { name: 'knob', ...knob, material: 3 }, { name: 'spout', ...spout, material: 3 }, { name: 'handle', ...grip, material: 4 },
];
// nested nodes with TRS: kettle -> parts; the knob and spout are placed through their own translation/rotation
const nodes = [
  { name: 'kettle', children: [1, 2, 3, 4, 5, 6], scale: [1, 1, 1], translation: [0, 0, 0] },
  { name: 'body', mesh: 0 }, { name: 'base', mesh: 1 }, { name: 'lid', mesh: 2 },
  { name: 'knob', mesh: 3, translation: [0, 0.835, 0] },
  { name: 'spout', mesh: 4, translation: [0, 0.3, 0.45], rotation: quatX(60) },
  { name: 'handle', mesh: 5 },
];
const kettle = pack(meshes, materials, nodes, { roots: [0], png: stripesPng(64, 64) });
const kettleBytes = glb(kettle);
writeFileSync(join(out, 'kettle.glb'), kettleBytes);

// ---------------------------------------------------------------- the gem (.gltf, embedded buffer, no normals)
const gv = [[0, 1, 0], [1, 0, 0], [0, 0, 1], [-1, 0, 0], [0, 0, -1], [0, -1, 0]];
const gi = [0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 1, 4, 5, 1, 2, 5, 2, 3, 5, 3, 4, 5, 4, 1];
const gpos = new Float32Array(gv.flat());
const gidx = new Uint16Array(gi);
const gbin = Buffer.concat([Buffer.from(gpos.buffer), Buffer.from(gidx.buffer)]);
const gem = {
  asset: { version: '2.0', generator: 'Lumeo SpinViewer demo model script' },
  scene: 0, scenes: [{ nodes: [0] }],
  nodes: [{ name: 'gem', children: [1], translation: [4, 2, -3] }, { name: 'octahedron', mesh: 0, scale: [0.6, 1.1, 0.6], rotation: [0, 0.2588, 0, 0.9659] }],
  meshes: [{ primitives: [{ attributes: { POSITION: 0 }, indices: 1, material: 0 }] }],
  materials: [{ pbrMetallicRoughness: { baseColorFactor: [0.38, 0.62, 0.92, 1], metallicFactor: 0.3, roughnessFactor: 0.18 } }],
  accessors: [
    { bufferView: 0, componentType: 5126, count: 6, type: 'VEC3', min: [-1, -1, -1], max: [1, 1, 1] },
    { bufferView: 1, componentType: 5123, count: gi.length, type: 'SCALAR' },
  ],
  bufferViews: [{ buffer: 0, byteOffset: 0, byteLength: gpos.byteLength, target: 34962 }, { buffer: 0, byteOffset: gpos.byteLength, byteLength: gidx.byteLength, target: 34963 }],
  buffers: [{ byteLength: gbin.length, uri: 'data:application/octet-stream;base64,' + gbin.toString('base64') }],
};
writeFileSync(join(out, 'gem.gltf'), JSON.stringify(gem));

console.log('kettle.glb', kettleBytes.length, 'bytes; gem.gltf written');
console.log('spout tip', [0, 0.3 + 0.55 * Math.cos(Math.PI / 3), 0.45 + 0.55 * Math.sin(Math.PI / 3)]);
