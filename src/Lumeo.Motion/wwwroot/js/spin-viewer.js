// Lumeo SpinViewer: a small self-contained 3D turntable viewer. No third-party code.
//   * glTF 2.0 loader (.glb binary and .gltf JSON with data: URIs or relative buffers/images)
//   * WebGL2 renderer with hemisphere ambient + key/fill light + exposure
//   * a 2D "floor" layer (contact shadow, tick ring, front dot) drawn under the 3D layer
//   * drag / momentum / autoplay / intro / eased spinTo, projected HTML hotspots
// Per-frame work stays in requestAnimationFrame; the frame loop only runs while something moves
// and while the viewer is on screen and the tab is visible. Blazor is only called for OnAngle.

const MAX_BYTES = 50 * 1024 * 1024;       // model file(s) size cap
const MAX_VERTICES = 2_000_000;           // after baking
const MAX_TRIANGLES = 4_000_000;
const MAX_NODES = 100_000;
const MAX_PRIMITIVES = 10_000;             // one draw call each
const MAX_BUFFERS = 64;
const MAX_DPR = 2;
const MAX_PIXELS = 4_000_000;             // backing store cap (per canvas)
const FOV_Y = 28 * Math.PI / 180;
const FIT_RADIUS = 1.28;
const TICKS = 120;                        // every 3 degrees
const MAJOR_EVERY = 10;

const instances = new Map();

class SpinError extends Error {
  constructor(code, message) { super(message || code); this.code = code; }
}

// ---------------------------------------------------------------- math (column-major mat4)

const ident = () => new Float64Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);

function mul(a, b) {
  const o = new Float64Array(16);
  for (let c = 0; c < 4; c++) {
    for (let r = 0; r < 4; r++) {
      o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3];
    }
  }
  return o;
}

function fromTRS(t, r, s) {
  const [x, y, z, w] = r;
  const x2 = x + x, y2 = y + y, z2 = z + z;
  const xx = x * x2, xy = x * y2, xz = x * z2, yy = y * y2, yz = y * z2, zz = z * z2;
  const wx = w * x2, wy = w * y2, wz = w * z2;
  const m = new Float64Array(16);
  m[0] = (1 - (yy + zz)) * s[0]; m[1] = (xy + wz) * s[0]; m[2] = (xz - wy) * s[0];
  m[4] = (xy - wz) * s[1]; m[5] = (1 - (xx + zz)) * s[1]; m[6] = (yz + wx) * s[1];
  m[8] = (xz + wy) * s[2]; m[9] = (yz - wx) * s[2]; m[10] = (1 - (xx + yy)) * s[2];
  m[12] = t[0]; m[13] = t[1]; m[14] = t[2]; m[15] = 1;
  return m;
}

function perspective(fovY, aspect, near, far) {
  const f = 1 / Math.tan(fovY / 2), nf = 1 / (near - far);
  const m = new Float64Array(16);
  m[0] = f / aspect; m[5] = f; m[10] = (far + near) * nf; m[11] = -1; m[14] = 2 * far * near * nf;
  return m;
}

function lookAt(eye, target, up) {
  let zx = eye[0] - target[0], zy = eye[1] - target[1], zz = eye[2] - target[2];
  let l = Math.hypot(zx, zy, zz) || 1; zx /= l; zy /= l; zz /= l;
  let xx = up[1] * zz - up[2] * zy, xy = up[2] * zx - up[0] * zz, xz = up[0] * zy - up[1] * zx;
  l = Math.hypot(xx, xy, xz) || 1; xx /= l; xy /= l; xz /= l;
  const yx = zy * xz - zz * xy, yy = zz * xx - zx * xz, yz = zx * xy - zy * xx;
  const m = new Float64Array(16);
  m[0] = xx; m[1] = yx; m[2] = zx; m[4] = xy; m[5] = yy; m[6] = zy; m[8] = xz; m[9] = yz; m[10] = zz;
  m[12] = -(xx * eye[0] + xy * eye[1] + xz * eye[2]);
  m[13] = -(yx * eye[0] + yy * eye[1] + yz * eye[2]);
  m[14] = -(zx * eye[0] + zy * eye[1] + zz * eye[2]);
  m[15] = 1;
  return m;
}

function rotY(theta) {
  const c = Math.cos(theta), s = Math.sin(theta);
  const m = ident();
  m[0] = c; m[2] = -s; m[8] = s; m[10] = c;
  return m;
}

const norm360 = a => ((a % 360) + 360) % 360;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
const smoothstep = (a, b, x) => { const t = clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); };
const easeInOut = t => t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
const easeOut = t => 1 - Math.pow(1 - t, 3);

// ---------------------------------------------------------------- glTF loading

const COMPONENTS = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT2: 4, MAT3: 9, MAT4: 16 };
const BYTES = { 5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4 };

async function fetchBytes(url, signal, budget, redirect = 'follow') {
  const res = await fetch(url, { signal, redirect });
  if (!res.ok) throw new SpinError('load', 'HTTP ' + res.status);
  const len = Number(res.headers.get('content-length'));
  if (len && budget.used + len > MAX_BYTES) {
    res.body?.cancel().catch(() => {});
    throw new SpinError('size');
  }
  if (!res.body) return new ArrayBuffer(0);
  // content-length may be missing or describe the compressed size, so the cap is enforced while the body streams in
  const reader = res.body.getReader();
  const chunks = [];
  let total = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    budget.used += value.byteLength;
    if (budget.used > MAX_BYTES) {
      reader.cancel().catch(() => {});
      throw new SpinError('size');
    }
    chunks.push(value);
  }
  const out = new Uint8Array(total);
  let at = 0;
  for (const c of chunks) { out.set(c, at); at += c.byteLength; }
  return out.buffer;
}

/** A file named inside the model may only be a data: URI or come from the model's own origin (fetched without redirects). */
function resolveResource(uri, base) {
  let u;
  try { u = new URL(uri, base); } catch { throw new SpinError('load', 'invalid resource uri'); }
  if (u.protocol === 'data:') return u.href;
  if ((u.protocol !== 'http:' && u.protocol !== 'https:') || u.origin !== new URL(base).origin) throw new SpinError('load', 'resource on another origin');
  return u.href;
}

function parseGlb(buf) {
  const dv = new DataView(buf);
  if (buf.byteLength < 20 || dv.getUint32(0, true) !== 0x46546c67) throw new SpinError('load', 'not a glb');
  if (dv.getUint32(4, true) !== 2) throw new SpinError('unsupported', 'glTF version');
  let off = 12, json = null, bin = null;
  const total = Math.min(dv.getUint32(8, true), buf.byteLength);
  while (off + 8 <= total) {
    const len = dv.getUint32(off, true), type = dv.getUint32(off + 4, true);
    const start = off + 8;
    if (start + len > buf.byteLength) throw new SpinError('load', 'truncated chunk');
    if (type === 0x4e4f534a && !json) json = JSON.parse(new TextDecoder().decode(new Uint8Array(buf, start, len)));
    else if (type === 0x004e4942 && !bin) bin = new Uint8Array(buf, start, len);
    off = start + len + ((4 - (len % 4)) % 4);
  }
  if (!json) throw new SpinError('load', 'no JSON chunk');
  return { json, bin };
}

const isUint = v => typeof v === 'number' && Number.isInteger(v) && v >= 0;

/**
 * Reads an accessor. Every size in the file is untrusted: counts, offsets and strides are validated against the
 * remaining budgets and the real buffer length BEFORE anything is allocated.
 * opts.max: element-count budget for this read; opts.expect: the count it must equal (NORMAL/TEXCOORD vs POSITION).
 */
function readAccessor(ctx, index, asIndices, opts = {}) {
  const a = ctx.json.accessors && ctx.json.accessors[index];
  if (!a) throw new SpinError('load', 'bad accessor');
  const comps = COMPONENTS[a.type], bytes = BYTES[a.componentType];
  if (!comps || !bytes) throw new SpinError('unsupported', 'accessor type');
  if (asIndices && a.type !== 'SCALAR') throw new SpinError('load', 'index accessor must be SCALAR');
  const n = a.count;
  if (!isUint(n)) throw new SpinError('load', 'bad accessor count');
  const max = opts.max === undefined ? MAX_VERTICES : opts.max;
  if (n > max || n * comps > Math.max(max, MAX_VERTICES) * 4) throw new SpinError('size', 'accessor too large');
  if (opts.expect !== undefined && n !== opts.expect) throw new SpinError('load', 'accessor count mismatch');
  const elem = comps * bytes;
  if (a.bufferView === undefined) {
    if (n * comps > 65536) throw new SpinError('load', 'accessor without data');   // not a way to ask for a huge zero array
    return asIndices ? new Uint32Array(n * comps) : new Float32Array(n * comps);
  }
  const bv = ctx.json.bufferViews && ctx.json.bufferViews[a.bufferView];
  if (!bv) throw new SpinError('load', 'bad bufferView');
  const buf = ctx.buffers[bv.buffer];
  if (!buf) throw new SpinError('load', 'missing buffer');
  const bvOff = bv.byteOffset === undefined ? 0 : bv.byteOffset, bvLen = bv.byteLength;
  const accOff = a.byteOffset === undefined ? 0 : a.byteOffset;
  if (!isUint(bvOff) || !isUint(bvLen) || !isUint(accOff) || bvOff + bvLen > buf.byteLength) throw new SpinError('load', 'bufferView out of range');
  const strideRaw = bv.byteStride === undefined ? 0 : bv.byteStride;
  if (!isUint(strideRaw) || (strideRaw !== 0 && (strideRaw < elem || strideRaw % 4 !== 0))) throw new SpinError('load', 'bad byteStride');
  const stride = strideRaw || elem;
  if (n > 0 && accOff + stride * (n - 1) + elem > bvLen) throw new SpinError('load', 'accessor out of range');
  const base = bvOff + accOff;
  const out = asIndices ? new Uint32Array(n * comps) : new Float32Array(n * comps);
  const dv = new DataView(buf.buffer, buf.byteOffset, buf.byteLength);
  const t = a.componentType, normalized = !!a.normalized && !asIndices;
  for (let i = 0; i < n; i++) {
    for (let j = 0; j < comps; j++) {
      const o = base + i * stride + j * bytes;
      let v;
      switch (t) {
        case 5126: v = dv.getFloat32(o, true); break;
        case 5125: v = dv.getUint32(o, true); break;
        case 5123: v = dv.getUint16(o, true); if (normalized) v /= 65535; break;
        case 5122: v = dv.getInt16(o, true); if (normalized) v = Math.max(v / 32767, -1); break;
        case 5121: v = dv.getUint8(o); if (normalized) v /= 255; break;
        default: v = dv.getInt8(o); if (normalized) v = Math.max(v / 127, -1); break;
      }
      out[i * comps + j] = v;
    }
  }
  return out;
}

function nodeLocal(node) {
  if (node.matrix && node.matrix.length === 16) return Float64Array.from(node.matrix);
  return fromTRS(node.translation || [0, 0, 0], node.rotation || [0, 0, 0, 1], node.scale || [1, 1, 1]);
}

function cross(a, b) { return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]; }

function normalMatrix(m) {
  const a0 = [m[0], m[1], m[2]], a1 = [m[4], m[5], m[6]], a2 = [m[8], m[9], m[10]];
  const c0 = cross(a1, a2), c1 = cross(a2, a0), c2 = cross(a0, a1);
  const det = a0[0] * c0[0] + a0[1] * c0[1] + a0[2] * c0[2];
  const s = det < 0 ? -1 : 1;
  return { n: [c0[0] * s, c0[1] * s, c0[2] * s, c1[0] * s, c1[1] * s, c1[2] * s, c2[0] * s, c2[1] * s, c2[2] * s], det };
}

function triangleCount(mode, length) {
  if (mode === 4) return Math.floor(length / 3);
  return Math.max(0, length - 2);                               // strips and fans
}

function toTriangles(mode, idx) {
  if (mode === 4) return idx.length % 3 === 0 ? idx : idx.subarray(0, idx.length - (idx.length % 3));
  const out = new Uint32Array(triangleCount(mode, idx.length) * 3);
  let o = 0;
  if (mode === 5) {
    for (let i = 2; i < idx.length; i++) {
      if (i % 2 === 0) { out[o++] = idx[i - 2]; out[o++] = idx[i - 1]; out[o++] = idx[i]; }
      else { out[o++] = idx[i - 1]; out[o++] = idx[i - 2]; out[o++] = idx[i]; }
    }
  } else if (mode === 6) {
    for (let i = 2; i < idx.length; i++) { out[o++] = idx[0]; out[o++] = idx[i - 1]; out[o++] = idx[i]; }
  }
  return out;
}

function computeNormals(pos, idx) {
  const nrm = new Float32Array(pos.length);
  for (let i = 0; i < idx.length; i += 3) {
    const a = idx[i] * 3, b = idx[i + 1] * 3, c = idx[i + 2] * 3;
    const ux = pos[b] - pos[a], uy = pos[b + 1] - pos[a + 1], uz = pos[b + 2] - pos[a + 2];
    const vx = pos[c] - pos[a], vy = pos[c + 1] - pos[a + 1], vz = pos[c + 2] - pos[a + 2];
    const nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
    for (const k of [a, b, c]) { nrm[k] += nx; nrm[k + 1] += ny; nrm[k + 2] += nz; }
  }
  for (let i = 0; i < nrm.length; i += 3) {
    const l = Math.hypot(nrm[i], nrm[i + 1], nrm[i + 2]) || 1;
    nrm[i] /= l; nrm[i + 1] /= l; nrm[i + 2] /= l;
  }
  return nrm;
}

const MAX_TEX_SIDE = 4096;
const MAX_TEX_PIXELS = 16_000_000;
const MAX_TEXTURES = 32;
const MAX_TEX_BYTES = 256 * 1024 * 1024;     // total decoded RGBA bytes

/**
 * Width/height from the PNG IHDR or the JPEG SOF marker without decoding, parsed strictly so the scanner cannot be
 * desynchronised from the browser's decoder. Anything unusual returns null (the texture is then skipped, never decoded).
 */
function imageSize(b) {
  const n = b.length;
  // PNG: signature, then the first chunk must be IHDR with length 13
  if (n >= 8 && b[0] === 0x89 && b[1] === 0x50 && b[2] === 0x4e && b[3] === 0x47 && b[4] === 0x0d && b[5] === 0x0a && b[6] === 0x1a && b[7] === 0x0a) {
    if (n < 24) return null;
    const dv = new DataView(b.buffer, b.byteOffset, b.byteLength);
    if (dv.getUint32(8) !== 13 || b[12] !== 0x49 || b[13] !== 0x48 || b[14] !== 0x44 || b[15] !== 0x52) return null;
    return { w: dv.getUint32(16), h: dv.getUint32(20) };
  }
  // JPEG: SOI, then a chain of FF <marker> segments. Only repeated FF fill bytes are tolerated between markers.
  if (n >= 4 && b[0] === 0xff && b[1] === 0xd8) {
    let i = 2, dim = null;
    while (i < n) {
      if (b[i] !== 0xff) return null;                          // garbage where a marker must be
      while (i < n && b[i] === 0xff) i++;                      // fill bytes
      if (i >= n) return null;
      const m = b[i++];
      if (m === 0x00) return null;                             // FF 00 is not a marker
      if (m === 0xd8 || m === 0xd9 || m === 0x01 || (m >= 0xd0 && m <= 0xd7)) return null;   // SOI/EOI/TEM/RSTn in the header: refuse
      if (m === 0xda) return dim;                              // SOS: the frame header must have come first
      if (i + 2 > n) return null;
      const len = (b[i] << 8) | b[i + 1];
      if (len < 2 || i + len > n) return null;
      if (m >= 0xc0 && m <= 0xcf && m !== 0xc4 && m !== 0xc8 && m !== 0xcc) {   // SOFn
        if (dim || len < 8) return null;                       // a second frame header, or too short to hold the size
        dim = { h: (b[i + 3] << 8) | b[i + 4], w: (b[i + 5] << 8) | b[i + 6] };
      }
      i += len;
    }
  }
  return null;
}

async function loadImage(ctx, index) {
  const img = ctx.json.images && ctx.json.images[index];
  if (!img) return null;
  try {
    if (ctx.texCount >= MAX_TEXTURES) throw new SpinError('size', 'too many textures');
    ctx.texCount++;
    let blob;
    if (img.bufferView !== undefined) {
      const bv = ctx.json.bufferViews && ctx.json.bufferViews[img.bufferView];
      const buf = bv && ctx.buffers[bv.buffer];
      if (!buf || !isUint(bv.byteLength) || !isUint(bv.byteOffset || 0) || (bv.byteOffset || 0) + bv.byteLength > buf.byteLength) return null;
      const start = bv.byteOffset || 0;
      blob = new Blob([buf.subarray(start, start + bv.byteLength)], { type: img.mimeType || 'image/png' });
    } else if (img.uri) {
      blob = new Blob([await fetchBytes(resolveResource(img.uri, ctx.baseUrl), ctx.signal, ctx.budget, 'error')], { type: img.mimeType || 'image/png' });
    } else return null;
    const head = new Uint8Array(await blob.slice(0, 262144).arrayBuffer());
    const dim = imageSize(head);
    if (!dim) return null;                                      // unknown format: never decoded, the mesh still shows
    if (!(dim.w > 0 && dim.h > 0) || dim.w > MAX_TEX_SIDE || dim.h > MAX_TEX_SIDE || dim.w * dim.h > MAX_TEX_PIXELS) throw new SpinError('size', 'texture too large');
    ctx.texBytes += dim.w * dim.h * 4;
    if (ctx.texBytes > MAX_TEX_BYTES) throw new SpinError('size', 'textures too large');
    const bmp = await createImageBitmap(blob, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
    // second line of defence: what the decoder produced must match the header and stay inside the caps
    if (bmp.width !== dim.w || bmp.height !== dim.h || bmp.width > MAX_TEX_SIDE || bmp.height > MAX_TEX_SIDE || bmp.width * bmp.height > MAX_TEX_PIXELS) {
      bmp.close();
      throw new SpinError('size', 'decoded texture differs from its header');
    }
    return bmp;
  } catch (e) {
    if (e instanceof SpinError && e.code !== 'load') throw e;
    if (e && e.name === 'AbortError') throw e;
    return null;                       // a texture that cannot be decoded is skipped, the mesh still shows
  }
}

/** Loads a glTF/GLB URL into baked, world-space triangle lists. Pure data, no GL. */
export async function loadModel(url, signal) {
  const budget = { used: 0 };
  const abs = new URL(url, document.baseURI).href;
  const first = await fetchBytes(abs, signal, budget);
  let json, bin = null;
  const head = new Uint8Array(first, 0, Math.min(4, first.byteLength));
  const isGlb = head.length === 4 && head[0] === 0x67 && head[1] === 0x6c && head[2] === 0x54 && head[3] === 0x46;
  if (isGlb) ({ json, bin } = parseGlb(first));
  else {
    try { json = JSON.parse(new TextDecoder().decode(first)); } catch { throw new SpinError('load', 'not a glTF file'); }
  }
  if (!json || !json.asset || !String(json.asset.version).startsWith('2')) throw new SpinError('unsupported', 'glTF 2.0 required');
  const required = json.extensionsRequired || [];
  if (required.some(e => /draco|meshopt|basisu|spz|gaussian/i.test(e))) throw new SpinError('unsupported', 'compressed geometry');

  const buffers = [];
  if ((json.buffers || []).length > MAX_BUFFERS) throw new SpinError('size', 'too many buffers');
  for (let i = 0; i < (json.buffers || []).length; i++) {
    const b = json.buffers[i];
    if (!b.uri) {
      if (i !== 0 || !bin) throw new SpinError('load', 'missing buffer data');
      buffers.push(bin);
    } else {
      const bytes = await fetchBytes(resolveResource(b.uri, abs), signal, budget, 'error');
      buffers.push(new Uint8Array(bytes));
    }
  }
  const ctx = { json, buffers, baseUrl: abs, signal, budget, texCount: 0, texBytes: 0 };

  // collect scene roots
  const nodes = json.nodes || [];
  if (!Array.isArray(nodes)) throw new SpinError('load', 'invalid nodes');
  if (nodes.length > MAX_NODES) throw new SpinError('size', 'too many nodes');
  let roots;
  if (json.scenes && json.scenes.length) roots = (json.scenes[json.scene || 0] || json.scenes[0]).nodes || [];
  else {
    const children = new Set();
    nodes.forEach(n => (n.children || []).forEach(c => children.add(c)));
    roots = nodes.map((_, i) => i).filter(i => !children.has(i));
  }

  const materials = (json.materials || []).map(m => {
    const pbr = m.pbrMetallicRoughness || {};
    const tex = pbr.baseColorTexture;
    return {
      base: pbr.baseColorFactor || [1, 1, 1, 1],
      metallic: pbr.metallicFactor === undefined ? 1 : pbr.metallicFactor,
      roughness: pbr.roughnessFactor === undefined ? 1 : pbr.roughnessFactor,
      textureIndex: tex && tex.index !== undefined ? tex.index : -1,
      emissive: m.emissiveFactor || [0, 0, 0],
      alphaMode: m.alphaMode || 'OPAQUE',
      cutoff: m.alphaCutoff === undefined ? 0.5 : m.alphaCutoff,
      doubleSided: !!m.doubleSided,
    };
  });
  const fallbackMaterial = { base: [1, 1, 1, 1], metallic: 0, roughness: 0.8, textureIndex: -1, emissive: [0, 0, 0], alphaMode: 'OPAQUE', cutoff: 0.5, doubleSided: false };

  const prims = [];
  let vertexTotal = 0, triTotal = 0, primTotal = 0;
  const stack = [];
  // glTF nodes form a strict tree: a node reached twice (shared child, cycle, repeated root) is refused, so the
  // stack can never hold more entries than there are nodes.
  const seen = new Set();
  const enter = (i, m, depth) => {
    if (!isUint(i) || i >= nodes.length || !nodes[i]) throw new SpinError('load', 'invalid node index');
    if (seen.has(i)) throw new SpinError('load', 'node reached twice');
    seen.add(i);
    stack.push({ i, m, depth });
  };
  for (const r of roots) enter(r, ident(), 0);
  while (stack.length) {
    const { i, m, depth } = stack.pop();
    const node = nodes[i];
    if (depth > 64) continue;
    const world = mul(m, nodeLocal(node));
    if (node.mesh !== undefined && json.meshes && json.meshes[node.mesh]) {
      const nm = normalMatrix(world);
      for (const p of json.meshes[node.mesh].primitives || []) {
        if (++primTotal > MAX_PRIMITIVES) throw new SpinError('size', 'too many primitives');
        const mode = p.mode === undefined ? 4 : p.mode;
        if (mode < 4 || mode > 6) continue;                      // points and lines are not drawn
        const attrs = p.attributes || {};
        if (attrs.POSITION === undefined) continue;
        const lpos = readAccessor(ctx, attrs.POSITION, false, { max: Math.min(MAX_VERTICES - vertexTotal, MAX_TRIANGLES * 3 - triTotal * 3) });
        const count = lpos.length / 3;
        if (!count) continue;
        vertexTotal += count;
        if (vertexTotal > MAX_VERTICES) throw new SpinError('size');
        let idx = p.indices !== undefined ? readAccessor(ctx, p.indices, true, { max: mode === 4 ? (MAX_TRIANGLES - triTotal) * 3 : (MAX_TRIANGLES - triTotal) + 2 }) : Uint32Array.from({ length: count }, (_, k) => k);
        if (triTotal + triangleCount(mode, idx.length) > MAX_TRIANGLES) throw new SpinError('size');
        idx = toTriangles(mode, idx);
        if (!idx.length) continue;
        const flip = nm.det < 0;
        const tri = new Uint32Array(idx.length);
        for (let k = 0; k < idx.length; k += 3) {
          const a = idx[k], b = idx[k + 1], c = idx[k + 2];
          if (a >= count || b >= count || c >= count) throw new SpinError('load', 'index out of range');
          tri[k] = a; tri[k + 1] = flip ? c : b; tri[k + 2] = flip ? b : c;
        }
        triTotal += tri.length / 3;
        if (triTotal > MAX_TRIANGLES) throw new SpinError('size');

        const pos = new Float32Array(lpos.length);
        for (let k = 0; k < lpos.length; k += 3) {
          const x = lpos[k], y = lpos[k + 1], z = lpos[k + 2];
          pos[k] = world[0] * x + world[4] * y + world[8] * z + world[12];
          pos[k + 1] = world[1] * x + world[5] * y + world[9] * z + world[13];
          pos[k + 2] = world[2] * x + world[6] * y + world[10] * z + world[14];
        }
        let nrm;
        if (attrs.NORMAL !== undefined) {
          const ln = readAccessor(ctx, attrs.NORMAL, false, { expect: count });
          nrm = new Float32Array(ln.length);
          const n = nm.n;
          for (let k = 0; k < ln.length; k += 3) {
            const x = ln[k], y = ln[k + 1], z = ln[k + 2];
            const nx = n[0] * x + n[3] * y + n[6] * z, ny = n[1] * x + n[4] * y + n[7] * z, nz = n[2] * x + n[5] * y + n[8] * z;
            const l = Math.hypot(nx, ny, nz) || 1;
            nrm[k] = nx / l; nrm[k + 1] = ny / l; nrm[k + 2] = nz / l;
          }
        } else nrm = computeNormals(pos, tri);
        const uv = attrs.TEXCOORD_0 !== undefined ? readAccessor(ctx, attrs.TEXCOORD_0, false, { expect: count }) : null;
        const mat = p.material !== undefined && materials[p.material] ? materials[p.material] : fallbackMaterial;
        prims.push({ pos, nrm, uv, idx: tri, mat });
      }
    }
    for (const c of node.children || []) enter(c, world, depth + 1);
  }
  if (!prims.length) throw new SpinError('load', 'the file contains no triangle meshes');

  // bounds
  let minX = Infinity, minY = Infinity, minZ = Infinity, maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
  for (const p of prims) {
    for (let k = 0; k < p.pos.length; k += 3) {
      const x = p.pos[k], y = p.pos[k + 1], z = p.pos[k + 2];
      if (!Number.isFinite(x + y + z)) throw new SpinError('load', 'non-finite vertex');
      if (x < minX) minX = x; if (x > maxX) maxX = x;
      if (y < minY) minY = y; if (y > maxY) maxY = y;
      if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
    }
  }
  const cx = (minX + maxX) / 2, cz = (minZ + maxZ) / 2;
  let rh = 0;
  for (const p of prims) {
    for (let k = 0; k < p.pos.length; k += 3) rh = Math.max(rh, Math.hypot(p.pos[k] - cx, p.pos[k + 2] - cz));
  }
  const height = maxY - minY;
  const radius = Math.hypot(rh, height / 2) || 1;

  // textures (decoded lazily per used index)
  const textures = new Map();
  for (const p of prims) {
    const ti = p.mat.textureIndex;
    if (ti < 0 || textures.has(ti) || !p.uv) continue;
    const t = json.textures && json.textures[ti];
    const bitmap = t && t.source !== undefined ? await loadImage(ctx, t.source) : null;
    const sampler = t && t.sampler !== undefined && json.samplers ? json.samplers[t.sampler] || {} : {};
    textures.set(ti, bitmap ? { bitmap, sampler } : null);
  }
  return {
    prims, textures, vertices: vertexTotal, triangles: triTotal,
    bounds: { min: [minX, minY, minZ], max: [maxX, maxY, maxZ] },
    offset: [cx, minY, cz], scale: 1 / radius, rh, height, bytes: budget.used,
    materials: materials.length, hasTextures: [...textures.values()].some(Boolean),
  };
}

// ---------------------------------------------------------------- shaders

const VERT = `#version 300 es
layout(location=0) in vec3 aPos; layout(location=1) in vec3 aNrm; layout(location=2) in vec2 aUv;
uniform mat4 uViewProj; uniform mat4 uModel; uniform mat3 uNormalMat;
out vec3 vN; out vec3 vW; out vec2 vUv;
void main(){ vec4 w = uModel * vec4(aPos, 1.0); vW = w.xyz; vN = uNormalMat * aNrm; vUv = aUv; gl_Position = uViewProj * w; }`;

const FRAG = `#version 300 es
precision highp float;
in vec3 vN; in vec3 vW; in vec2 vUv;
uniform vec4 uBase; uniform sampler2D uTex; uniform bool uHasTex;
uniform float uMetal; uniform float uRough; uniform float uExposure; uniform vec3 uEmissive;
uniform vec3 uCam; uniform vec3 uKey; uniform vec3 uFill; uniform float uCutoff; uniform int uAlphaMode;
out vec4 outColor;
vec3 toLinear(vec3 c){ return pow(c, vec3(2.2)); }
void main(){
  vec3 N = normalize(vN); if (!gl_FrontFacing) N = -N;
  vec4 base = uBase;
  if (uHasTex) { vec4 t = texture(uTex, vUv); base.rgb *= toLinear(t.rgb); base.a *= t.a; }
  if (uAlphaMode == 1 && base.a < uCutoff) discard;
  if (uAlphaMode == 2 && base.a < 0.02) discard;
  vec3 sky = vec3(0.80, 0.84, 0.92), ground = vec3(0.20, 0.19, 0.21);
  vec3 hemi = mix(ground, sky, N.y * 0.5 + 0.5) * 0.85;
  float nl = max(dot(N, uKey), 0.0), nf = max(dot(N, uFill), 0.0);
  vec3 irradiance = hemi + vec3(1.0, 0.97, 0.92) * nl * 1.9 + vec3(0.55, 0.62, 0.8) * nf * 0.45;
  vec3 diffuse = base.rgb * (1.0 - uMetal) * irradiance;
  vec3 V = normalize(uCam - vW);
  vec3 F0 = mix(vec3(0.04), base.rgb, uMetal);
  float gloss = 1.0 - uRough;
  float shin = mix(6.0, 220.0, gloss * gloss);
  vec3 H = normalize(uKey + V);
  vec3 spec = F0 * pow(max(dot(N, H), 0.0), shin) * (shin + 8.0) / 25.0 * nl;
  vec3 R = reflect(-V, N);
  vec3 env = mix(ground, sky * 1.15, R.y * 0.5 + 0.5) * F0 * (0.25 + 0.75 * gloss);
  vec3 c = (diffuse + spec + env + uEmissive) * uExposure;
  c = c / (1.0 + 0.15 * c);
  c = pow(clamp(c, 0.0, 1.0), vec3(1.0 / 2.2));
  outColor = vec4(c, 1.0);
}`;

function compile(gl, type, src) {
  const s = gl.createShader(type);
  gl.shaderSource(s, src); gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new SpinError('webgl', gl.getShaderInfoLog(s) || 'shader');
  return s;
}

function buildGpu(inst) {
  const gl = inst.gl, model = inst.model;
  const prog = gl.createProgram();
  gl.attachShader(prog, compile(gl, gl.VERTEX_SHADER, VERT));
  gl.attachShader(prog, compile(gl, gl.FRAGMENT_SHADER, FRAG));
  gl.linkProgram(prog);
  if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw new SpinError('webgl', gl.getProgramInfoLog(prog) || 'link');
  const u = {};
  for (const n of ['uViewProj', 'uModel', 'uNormalMat', 'uBase', 'uTex', 'uHasTex', 'uMetal', 'uRough', 'uExposure', 'uEmissive', 'uCam', 'uKey', 'uFill', 'uCutoff', 'uAlphaMode']) u[n] = gl.getUniformLocation(prog, n);
  const texById = new Map();
  const aniso = gl.getExtension('EXT_texture_filter_anisotropic');
  for (const [ti, t] of model.textures) {
    if (!t) { texById.set(ti, null); continue; }
    let bmp = t.bitmap;
    const max = gl.getParameter(gl.MAX_TEXTURE_SIZE);
    const tex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, bmp);
    gl.generateMipmap(gl.TEXTURE_2D);
    const s = t.sampler || {};
    const wrap = w => w === 33071 ? gl.CLAMP_TO_EDGE : w === 33648 ? gl.MIRRORED_REPEAT : gl.REPEAT;
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, wrap(s.wrapS));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, wrap(s.wrapT));
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, s.magFilter === 9728 ? gl.NEAREST : gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, s.minFilter === 9728 ? gl.NEAREST : gl.LINEAR_MIPMAP_LINEAR);
    if (aniso) gl.texParameterf(gl.TEXTURE_2D, aniso.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(4, gl.getParameter(aniso.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
    texById.set(ti, tex);
  }
  const draws = [];
  for (const p of model.prims) {
    const vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    const n = p.pos.length / 3;
    const data = new Float32Array(n * 8);
    for (let i = 0; i < n; i++) {
      data[i * 8] = p.pos[i * 3]; data[i * 8 + 1] = p.pos[i * 3 + 1]; data[i * 8 + 2] = p.pos[i * 3 + 2];
      data[i * 8 + 3] = p.nrm[i * 3]; data[i * 8 + 4] = p.nrm[i * 3 + 1]; data[i * 8 + 5] = p.nrm[i * 3 + 2];
      if (p.uv) { data[i * 8 + 6] = p.uv[i * 2]; data[i * 8 + 7] = p.uv[i * 2 + 1]; }
    }
    const vb = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, vb);
    gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 32, 0);
    gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 3, gl.FLOAT, false, 32, 12);
    gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 2, gl.FLOAT, false, 32, 24);
    const ib = gl.createBuffer();
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ib);
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, p.idx, gl.STATIC_DRAW);
    gl.bindVertexArray(null);
    draws.push({ vao, count: p.idx.length, mat: p.mat, tex: p.uv ? texById.get(p.mat.textureIndex) || null : null, vb, ib });
  }
  inst.gpu = { prog, u, draws, texById };
}

function freeGpu(inst) {
  const gl = inst.gl, g = inst.gpu;
  if (!gl || !g) return;
  try {
    for (const d of g.draws) { gl.deleteVertexArray(d.vao); gl.deleteBuffer(d.vb); gl.deleteBuffer(d.ib); }
    for (const t of g.texById.values()) if (t) gl.deleteTexture(t);
    gl.deleteProgram(g.prog);
  } catch { /* context already gone */ }
  inst.gpu = null;
}

// ---------------------------------------------------------------- instance

function defaults() {
  return {
    model: null, start: -32, reverse: false, sensitivity: 1, inertia: true, autoplay: true, autoplaySpeed: 22,
    resume: 2600, tilt: 16, zoom: 1, exposure: 1, ring: true, shadow: true, intro: true, step: 10,
    reportAngle: false, reportEvents: false, strings: {},
  };
}

function setState(inst, state, text) {
  inst.state = state;
  inst.root.dataset.state = state;
  if (inst.statusEl) inst.statusEl.textContent = text || '';
}

export function init(el, options, dotnet) {
  dispose(el);
  const root = el;
  const inst = {
    root, o: Object.assign(defaults(), options || {}), dotnet,
    glCanvas: root.querySelector('.lumeo-spin-gl'), floorCanvas: root.querySelector('.lumeo-spin-floor'),
    statusEl: root.querySelector('.lumeo-spin-status'), liveEl: root.querySelector('.lumeo-spin-live'),
    pinsEl: root.querySelector('.lumeo-spin-pins'),
    gl: null, ctx2d: null, gpu: null, model: null, state: 'loading', abort: null,
    angle: 0, vel: 0, apVel: 0, dragging: false, tween: null, samples: [], lastInteract: -1e9,
    autoplayOn: true, visible: true, hidden: document.hidden, raf: 0, last: 0, wake: 0,
    w: 0, h: 0, dpr: 1, view: null, pins: [], openPin: null, reduced: false,
    lastReported: -1, lastReportAt: 0, reportTimer: 0, reportBusy: false, liveTimer: 0,
    colors: { ink: '#888', accent: '#888', shadow: '#000', shadowOpacity: 0.4 }, disposed: false, lost: false,
    cleanups: [], pointerId: -1,
  };
  instances.set(el, inst);
  inst.angle = inst.o.start;
  inst.autoplayOn = !!inst.o.autoplay;
  setState(inst, 'loading', inst.o.strings.loading || '');

  const mq = window.matchMedia('(prefers-reduced-motion: reduce)');
  inst.reduced = mq.matches;
  const onMq = e => { inst.reduced = e.matches; schedule(inst); };
  mq.addEventListener('change', onMq);
  inst.cleanups.push(() => mq.removeEventListener('change', onMq));

  // size + visibility + theme
  const ro = new ResizeObserver(() => { resize(inst); schedule(inst); });
  ro.observe(root);
  inst.cleanups.push(() => ro.disconnect());
  const io = new IntersectionObserver(entries => {
    inst.visible = entries[entries.length - 1].isIntersecting;
    if (inst.visible) { inst.last = performance.now(); schedule(inst); }
  });
  io.observe(root);
  inst.cleanups.push(() => io.disconnect());
  const onVis = () => { inst.hidden = document.hidden; if (!inst.hidden) { inst.last = performance.now(); schedule(inst); } };
  document.addEventListener('visibilitychange', onVis);
  inst.cleanups.push(() => document.removeEventListener('visibilitychange', onVis));
  const mo = new MutationObserver(() => { refreshColors(inst); schedule(inst); });
  mo.observe(document.documentElement, { attributes: true, attributeFilter: ['class', 'style', 'data-theme', 'data-color-scheme'] });
  mo.observe(root, { attributes: true, attributeFilter: ['style', 'class'] });
  inst.cleanups.push(() => mo.disconnect());
  const mqDark = window.matchMedia('(prefers-color-scheme: dark)');
  const onDark = () => { refreshColors(inst); schedule(inst); };
  mqDark.addEventListener('change', onDark);
  inst.cleanups.push(() => mqDark.removeEventListener('change', onDark));

  wireInput(inst);
  scanPins(inst);
  refreshColors(inst);
  resize(inst);
  loadInto(inst, inst.o.model);
  return true;
}

async function loadInto(inst, url) {
  if (inst.abort) inst.abort.abort();
  freeGpu(inst);
  if (inst.model) { for (const t of inst.model.textures.values()) if (t) t.bitmap.close(); inst.model = null; }
  inst.root.removeAttribute('data-ready');
  inst.loadedUrl = url;
  if (!url) { setState(inst, 'empty', ''); return; }
  const ctl = new AbortController();
  inst.abort = ctl;
  setState(inst, 'loading', inst.o.strings.loading || '');
  try {
    if (!inst.gl && !initGl(inst)) throw new SpinError('webgl');
    const model = await loadModel(url, ctl.signal);
    if (inst.disposed || ctl.signal.aborted) { for (const t of model.textures.values()) if (t) t.bitmap.close(); return; }
    inst.model = model;
    const glMax = inst.gl.getParameter(inst.gl.MAX_TEXTURE_SIZE);
    for (const [k, t] of model.textures) {            // the driver's limit can be below our 4096 cap: downscale instead of failing the upload
      if (t && (t.bitmap.width > glMax || t.bitmap.height > glMax)) {
        const f = glMax / Math.max(t.bitmap.width, t.bitmap.height);
        const small = await createImageBitmap(t.bitmap, { resizeWidth: Math.max(1, Math.floor(t.bitmap.width * f)), resizeHeight: Math.max(1, Math.floor(t.bitmap.height * f)), resizeQuality: 'medium' });
        t.bitmap.close(); t.bitmap = small;
      }
    }
    buildGpu(inst);
    inst.view = null;
    setState(inst, 'ready', '');
    inst.root.dataset.ready = '';
    inst.angle = inst.o.start;
    if (inst.o.intro && !inst.reduced) {
      startTween(inst, inst.o.start, 1500, easeOut, inst.o.start - 300);
    } else inst.lastInteract = -1e9;
    inst.lastReported = -1;
    schedule(inst);
    notifyLoaded(inst);
  } catch (e) {
    if (inst.disposed || (e && e.name === 'AbortError')) return;
    const code = e instanceof SpinError ? e.code : 'load';
    const s = inst.o.strings;
    const text = code === 'size' ? s.errorTooLarge : code === 'unsupported' ? s.errorUnsupported : code === 'webgl' ? s.errorWebGl : s.errorLoad;
    setState(inst, 'error', text || code);
    if (code === 'load') console.warn('[Lumeo SpinViewer] could not load model:', e && e.message ? e.message : e);
    notifyError(inst, code);
    draw(inst);
  }
}

function initGl(inst) {
  const gl = inst.glCanvas.getContext('webgl2', { antialias: true, alpha: true, premultipliedAlpha: true, depth: true, powerPreference: 'default' });
  if (!gl) return false;
  inst.gl = gl;
  inst.ctx2d = inst.floorCanvas.getContext('2d');
  const c = inst.glCanvas;
  const lost = e => { e.preventDefault(); inst.lost = true; inst.gpu = null; };
  const restored = () => {
    inst.lost = false;
    try { if (inst.model) buildGpu(inst); } catch { setState(inst, 'error', inst.o.strings.errorWebGl || 'webgl'); }
    schedule(inst);
  };
  c.addEventListener('webglcontextlost', lost);
  c.addEventListener('webglcontextrestored', restored);
  inst.cleanups.push(() => { c.removeEventListener('webglcontextlost', lost); c.removeEventListener('webglcontextrestored', restored); });
  return true;
}

function notifyLoaded(inst) {
  if (inst.o.reportEvents && inst.dotnet) inst.dotnet.invokeMethodAsync('NotifyLoaded').catch(() => { });
}
function notifyError(inst, code) {
  if (inst.o.reportEvents && inst.dotnet) inst.dotnet.invokeMethodAsync('NotifyError', code).catch(() => { });
}

export function configure(el, options) {
  const inst = instances.get(el);
  if (!inst) return;
  const prev = inst.o;
  inst.o = Object.assign(defaults(), options || {});
  inst.autoplayOn = !!inst.o.autoplay;
  if (inst.o.model !== inst.loadedUrl) loadInto(inst, inst.o.model);
  else if (inst.o.start !== prev.start && !inst.dragging && !inst.tween) startTween(inst, inst.o.start, 500, easeInOut);
  scanPins(inst);
  refreshColors(inst);
  resize(inst);
  inst.view = null;
  schedule(inst);
}

export function spinTo(el, degrees) {
  const inst = instances.get(el);
  if (!inst) return Promise.resolve();
  markTouched(inst);
  return new Promise(resolve => {
    const d = ((degrees - inst.angle) % 360 + 540) % 360 - 180;
    startTween(inst, inst.angle + d, clamp(380 + Math.abs(d) * 5, 380, 1300), easeInOut, undefined, resolve);
  });
}
export function play(el) {
  const inst = instances.get(el); if (!inst) return;
  inst.autoplayOn = true; inst.lastInteract = -1e9; schedule(inst);
}
export function pause(el) {
  const inst = instances.get(el); if (!inst) return;
  inst.autoplayOn = false; schedule(inst);
}
export function reset(el) {
  const inst = instances.get(el); if (!inst) return Promise.resolve();
  inst.autoplayOn = !!inst.o.autoplay;
  return new Promise(resolve => {
    const d = ((inst.o.start - inst.angle) % 360 + 540) % 360 - 180;
    startTween(inst, inst.angle + d, clamp(380 + Math.abs(d) * 5, 380, 1300), easeInOut, undefined, resolve);
  });
}

export function getState(el) {
  const inst = instances.get(el);
  if (!inst) return null;
  return {
    state: inst.state, angle: inst.angle, normalised: norm360(inst.angle), autoplayOn: inst.autoplayOn, reduced: inst.reduced,
    vertices: inst.model ? inst.model.vertices : 0, triangles: inst.model ? inst.model.triangles : 0,
    textures: inst.model ? inst.model.hasTextures : false, size: [inst.w, inst.h], running: !!inst.raf,
    pins: inst.pins.map(p => ({ opacity: Number(p.el.style.opacity || 1), hidden: p.el.hidden || p.el.dataset.hidden === '' })),
  };
}

export function dispose(el) {
  const inst = instances.get(el);
  if (!inst) return;
  inst.disposed = true;
  instances.delete(el);
  if (inst.abort) inst.abort.abort();
  if (inst.raf) cancelAnimationFrame(inst.raf);
  clearTimeout(inst.wake); clearTimeout(inst.reportTimer); clearTimeout(inst.liveTimer);
  for (const c of inst.cleanups) { try { c(); } catch { /* ignore */ } }
  freeGpu(inst);
  if (inst.model) { for (const t of inst.model.textures.values()) if (t) { try { t.bitmap.close(); } catch { /* */ } } inst.model = null; }
  if (inst.tween && inst.tween.resolve) inst.tween.resolve();
  if (inst.gl) { try { const x = inst.gl.getExtension('WEBGL_lose_context'); if (x) x.loseContext(); } catch { /* */ } }
  inst.gl = null; inst.dotnet = null;
}

// ---------------------------------------------------------------- sizing, colours

function resize(inst) {
  const r = inst.root.getBoundingClientRect();
  const cssW = Math.max(1, Math.round(r.width)), cssH = Math.max(1, Math.round(r.height));
  let dpr = Math.min(window.devicePixelRatio || 1, MAX_DPR);
  if (cssW * cssH * dpr * dpr > MAX_PIXELS) dpr = Math.sqrt(MAX_PIXELS / (cssW * cssH));
  const bw = Math.max(1, Math.round(cssW * dpr)), bh = Math.max(1, Math.round(cssH * dpr));
  inst.w = cssW; inst.h = cssH; inst.dpr = dpr; inst.view = null;
  for (const c of [inst.glCanvas, inst.floorCanvas]) {
    if (c && (c.width !== bw || c.height !== bh)) { c.width = bw; c.height = bh; }
  }
}

function probeColor(inst, expr) {
  let p = inst.probe;
  if (!p) {
    p = inst.root.querySelector('.lumeo-spin-probe');      // rendered by the component (never append foreign nodes into a Blazor-managed element)
    if (!p) return '#888';
    inst.probe = p;
  }
  p.style.color = '';
  p.style.color = expr;
  return getComputedStyle(p).color || '#888';
}

function refreshColors(inst) {
  const cs = getComputedStyle(inst.root);
  inst.colors = {
    ink: probeColor(inst, 'var(--lumeo-spin-viewer-ink)'),
    accent: probeColor(inst, 'var(--lumeo-spin-viewer-accent)'),
    shadow: probeColor(inst, 'var(--lumeo-spin-viewer-shadow)'),
    shadowOpacity: clamp(parseFloat(cs.getPropertyValue('--lumeo-spin-viewer-shadow-opacity')) || 0.4, 0, 1),
  };
}

// ---------------------------------------------------------------- animation state

function startTween(inst, to, dur, ease, fromOverride, resolve) {
  if (inst.tween && inst.tween.resolve) inst.tween.resolve();
  inst.vel = 0;
  if (inst.reduced) {
    inst.angle = to; inst.tween = null; inst.lastInteract = performance.now();
    if (resolve) resolve();
    schedule(inst);
    return;
  }
  const from = fromOverride === undefined ? inst.angle : fromOverride;
  inst.angle = from;
  inst.tween = { from, to, dur, ease, t0: performance.now(), resolve };
  schedule(inst);
}

function autoplayWanted(inst, now) {
  return inst.autoplayOn && !inst.reduced && inst.state === 'ready' && !inst.dragging && !inst.tween
    && inst.vel === 0 && !inst.openPin && now - inst.lastInteract >= inst.o.resume;
}

function wantsFrames(inst, now) {
  return !!inst.tween || inst.vel !== 0 || inst.apVel !== 0 || autoplayWanted(inst, now);
}

function schedule(inst) {
  if (inst.disposed || inst.raf || !inst.visible || inst.hidden) return;
  inst.last = performance.now();
  inst.raf = requestAnimationFrame(t => tick(inst, t));
}

function armWake(inst) {
  clearTimeout(inst.wake);
  if (!inst.autoplayOn || inst.reduced) return;
  const wait = Math.max(0, inst.o.resume - (performance.now() - inst.lastInteract)) + 16;
  inst.wake = setTimeout(() => schedule(inst), wait);
}

function tick(inst, now) {
  inst.raf = 0;
  if (inst.disposed) return;
  const dt = clamp((now - inst.last) / 1000, 0, 0.05);
  inst.last = now;
  step(inst, performance.now(), dt);
  draw(inst);
  reportAngle(inst);
  const t = performance.now();
  if (!inst.visible || inst.hidden) return;            // paused: IntersectionObserver / visibilitychange restart the loop
  if (wantsFrames(inst, t)) { inst.raf = requestAnimationFrame(x => tick(inst, x)); }
  else armWake(inst);
}

function step(inst, now, dt) {
  const o = inst.o;
  if (inst.tween) {
    const tw = inst.tween, t = (now - tw.t0) / tw.dur;
    if (t >= 1) {
      inst.angle = tw.to; inst.tween = null; inst.lastInteract = now;
      if (tw.resolve) tw.resolve();
    } else inst.angle = tw.from + (tw.to - tw.from) * tw.ease(Math.max(0, t));
  } else if (!inst.dragging && inst.vel !== 0) {
    inst.angle += inst.vel * dt;
    inst.vel *= Math.exp(-3.2 * dt);
    if (Math.abs(inst.vel) < 4) { inst.vel = 0; inst.lastInteract = now; }
  }
  const want = autoplayWanted(inst, now);
  const target = want ? o.autoplaySpeed * (o.reverse ? -1 : 1) : 0;
  inst.apVel += (target - inst.apVel) * (1 - Math.exp(-dt / 0.35));
  if (!want && Math.abs(inst.apVel) < 0.05) inst.apVel = 0;
  if (!inst.tween && !inst.dragging && inst.vel === 0) inst.angle += inst.apVel * dt;
}

// ---------------------------------------------------------------- input

function markTouched(inst) { inst.root.dataset.touched = ''; }

function wireInput(inst) {
  const root = inst.root;
  const onDown = e => {
    if (e.button !== undefined && e.button !== 0) return;
    if (e.target.closest && e.target.closest('.lumeo-spin-pin')) return;
    if (inst.state !== 'ready') return;
    closePin(inst, false);
    markTouched(inst);
    if (inst.tween && inst.tween.resolve) inst.tween.resolve();
    inst.tween = null; inst.vel = 0; inst.apVel = 0;
    inst.dragging = true; inst.pointerId = e.pointerId; inst.lastX = e.clientX;
    inst.samples = [{ t: performance.now(), a: inst.angle }];
    root.dataset.dragging = '';
    try { root.setPointerCapture(e.pointerId); } catch { /* */ }
    inst.lastInteract = performance.now();
    schedule(inst);
  };
  const onMove = e => {
    if (!inst.dragging || e.pointerId !== inst.pointerId) return;
    const dx = e.clientX - inst.lastX;
    inst.lastX = e.clientX;
    const perPx = (360 * inst.o.sensitivity) / Math.max(1, inst.root.clientWidth);
    inst.angle += dx * perPx * (inst.o.reverse ? -1 : 1);
    const t = performance.now();
    inst.samples.push({ t, a: inst.angle });
    while (inst.samples.length > 2 && t - inst.samples[0].t > 100) inst.samples.shift();
    inst.lastInteract = t;
    schedule(inst);
  };
  const end = e => {
    if (!inst.dragging || (e && e.pointerId !== inst.pointerId)) return;
    inst.dragging = false;
    delete root.dataset.dragging;
    try { root.releasePointerCapture(inst.pointerId); } catch { /* */ }
    const t = performance.now();
    inst.lastInteract = t;
    const s = inst.samples;
    if (inst.o.inertia && !inst.reduced && s.length >= 2 && t - s[s.length - 1].t < 80) {
      const a = s[0], b = s[s.length - 1];
      const dt = (b.t - a.t) / 1000;
      const v = dt > 0.001 ? (b.a - a.a) / dt : 0;
      if (Math.abs(v) > 30) inst.vel = clamp(v, -1440, 1440);
    }
    inst.samples = [];
    schedule(inst);
  };
  root.addEventListener('pointerdown', onDown);
  root.addEventListener('pointermove', onMove);
  root.addEventListener('pointerup', end);
  root.addEventListener('pointercancel', end);
  root.addEventListener('lostpointercapture', end);

  const onKey = e => {
    if (e.target !== root || inst.state !== 'ready') return;
    const dir = inst.o.reverse ? -1 : 1;
    let handled = true;
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
      markTouched(inst);
      const base = inst.tween ? inst.tween.to : inst.angle;
      const to = base + (e.key === 'ArrowRight' ? 1 : -1) * dir * inst.o.step * (e.shiftKey ? 3 : 1);
      startTween(inst, to, 180, easeInOut);
      announce(inst, to);
    } else if (e.key === 'Home') {
      markTouched(inst);
      const d = ((inst.o.start - inst.angle) % 360 + 540) % 360 - 180;
      const to = inst.angle + d;
      startTween(inst, to, 380, easeInOut);
      announce(inst, to);
    } else handled = false;
    if (handled) { e.preventDefault(); inst.lastInteract = performance.now(); }
  };
  const onKeyPin = e => {
    if (e.key === 'Escape' && inst.openPin) {
      const btn = inst.openPin.btn;
      closePin(inst, false);
      btn.focus();
      e.stopPropagation();
    }
  };
  root.addEventListener('keydown', onKey);
  root.addEventListener('keydown', onKeyPin);
  const onDocDown = e => { if (inst.openPin && !inst.openPin.el.contains(e.target)) closePin(inst, false); };
  document.addEventListener('pointerdown', onDocDown, true);
  inst.cleanups.push(() => {
    root.removeEventListener('pointerdown', onDown); root.removeEventListener('pointermove', onMove);
    root.removeEventListener('pointerup', end); root.removeEventListener('pointercancel', end);
    root.removeEventListener('lostpointercapture', end);
    root.removeEventListener('keydown', onKey); root.removeEventListener('keydown', onKeyPin);
    document.removeEventListener('pointerdown', onDocDown, true);
  });
}

function announce(inst, angle) {
  if (!inst.liveEl) return;
  clearTimeout(inst.liveTimer);
  inst.liveTimer = setTimeout(() => {
    inst.liveEl.textContent = Math.round(norm360(angle)) + ' ' + (inst.o.strings.degrees || '');
  }, 250);
}

// ---------------------------------------------------------------- hotspots

function parse3(s) {
  if (!s) return null;
  const v = s.split(',').map(Number);
  return v.length === 3 && v.every(Number.isFinite) ? v : null;
}

function scanPins(inst) {
  if (inst.openPin) closePin(inst, false);
  inst.pins = [];
  if (!inst.pinsEl) return;
  for (const el of inst.pinsEl.querySelectorAll('.lumeo-spin-pin')) {
    const p = parse3(el.dataset.p);
    if (!p) { el.hidden = true; continue; }
    const n = parse3(el.dataset.n);
    let nl = null;
    if (n) { const l = Math.hypot(n[0], n[1], n[2]); if (l > 1e-9) nl = [n[0] / l, n[1] / l, n[2] / l]; }
    const btn = el.querySelector('.lumeo-spin-pin-btn');
    const card = el.querySelector('.lumeo-spin-pin-card');
    const pin = { el, btn, card, p, n: nl, x: NaN, y: NaN, op: -1 };
    if (btn && card) {
      btn.setAttribute('aria-expanded', 'false');
      btn.setAttribute('aria-controls', card.id);
      card.hidden = true;
      btn.onclick = ev => { ev.stopPropagation(); if (inst.openPin === pin) closePin(inst, false); else openPin(inst, pin); };
    }
    el.dataset.hidden = '';
    inst.pins.push(pin);
  }
}

function openPin(inst, pin) {
  closePin(inst, false);
  inst.openPin = pin;
  pin.card.hidden = false;
  pin.btn.setAttribute('aria-expanded', 'true');
  pin.el.dataset.open = '';
  placeCard(inst, pin);
  markTouched(inst);
}

function closePin(inst, restore) {
  const pin = inst.openPin;
  if (!pin) return;
  pin.card.hidden = true;
  pin.btn.setAttribute('aria-expanded', 'false');
  delete pin.el.dataset.open;
  inst.openPin = null;
  inst.lastInteract = performance.now();
  if (restore) pin.btn.focus();
  schedule(inst);
}

function placeCard(inst, pin) {
  const card = pin.card;
  card.style.setProperty('--lumeo-spin-shift', '0px');
  delete pin.el.dataset.side;
  const root = inst.root.getBoundingClientRect();
  let r = card.getBoundingClientRect();
  if (r.top < root.top + 4) { pin.el.dataset.side = 'below'; r = card.getBoundingClientRect(); }
  let shift = 0;
  if (r.left < root.left + 6) shift = root.left + 6 - r.left;
  else if (r.right > root.right - 6) shift = root.right - 6 - r.right;
  card.style.setProperty('--lumeo-spin-shift', shift + 'px');
}

function updatePins(inst, v) {
  for (const pin of inst.pins) {
    if (!v || !inst.model) { setPinVisible(pin, 0); continue; }
    const m = inst.model, s = m.scale;
    const hx = (pin.p[0] - m.offset[0]) * s, hy = (pin.p[1] - m.offset[1]) * s, hz = (pin.p[2] - m.offset[2]) * s;
    const c = v.cosA, sn = v.sinA;
    const wx = hx * c + hz * sn, wy = hy, wz = -hx * sn + hz * c;
    const sp = project(v, wx, wy, wz);
    let opacity = 1;
    if (pin.n) {
      const nx = pin.n[0] * c + pin.n[2] * sn, ny = pin.n[1], nz = -pin.n[0] * sn + pin.n[2] * c;
      let ex = v.eye[0] - wx, ey = v.eye[1] - wy, ez = v.eye[2] - wz;
      const l = Math.hypot(ex, ey, ez) || 1;
      opacity = smoothstep(0.03, 0.3, (nx * ex + ny * ey + nz * ez) / l);
    }
    if (sp.x < -20 || sp.x > inst.w + 20 || sp.y < -20 || sp.y > inst.h + 20) opacity = 0;
    if (pin.x !== sp.x || pin.y !== sp.y) {
      pin.el.style.transform = 'translate3d(' + sp.x.toFixed(2) + 'px,' + sp.y.toFixed(2) + 'px,0)';
      pin.x = sp.x; pin.y = sp.y;
    }
    setPinVisible(pin, opacity);
    if (opacity < 0.05 && inst.openPin === pin) closePin(inst, false);
  }
}

function setPinVisible(pin, op) {
  const q = Math.round(op * 100) / 100;
  if (q === pin.op) return;
  pin.op = q;
  pin.el.style.opacity = String(q);
  if (q < 0.05) pin.el.dataset.hidden = ''; else delete pin.el.dataset.hidden;
}

// ---------------------------------------------------------------- drawing

function viewState(inst) {
  if (inst.view && inst.view.angle === inst.angle) return inst.view;
  const m = inst.model;
  const aspect = inst.w / inst.h;
  const o = inst.o;
  const tanY = Math.tan(FOV_Y / 2), tanX = tanY * aspect;
  const dist = FIT_RADIUS / Math.sin(Math.atan(Math.min(tanX, tanY))) / clamp(o.zoom, 0.1, 10);
  const el = clamp(o.tilt, -80, 80) * Math.PI / 180;
  const ty = m ? m.height * m.scale / 2 : 0.5;
  const target = [0, ty, 0];
  const eye = [0, ty + dist * Math.sin(el), dist * Math.cos(el)];
  const view = lookAt(eye, target, [0, 1, 0]);
  const proj = perspective(FOV_Y, aspect, dist * 0.05, dist * 4);
  const vp = mul(proj, view);
  const a = inst.angle * Math.PI / 180;
  const v = { angle: inst.angle, eye, vp, dist, cosA: Math.cos(a), sinA: Math.sin(a), a };
  inst.view = v;
  return v;
}

function project(v, x, y, z) {
  const m = v.vp;
  const cx = m[0] * x + m[4] * y + m[8] * z + m[12];
  const cy = m[1] * x + m[5] * y + m[9] * z + m[13];
  const cw = m[3] * x + m[7] * y + m[11] * z + m[15];
  const iw = 1 / (cw || 1e-9);
  return { x: (cx * iw * 0.5 + 0.5) * v.w, y: (1 - (cy * iw * 0.5 + 0.5)) * v.h };
}

function draw(inst) {
  const v0 = viewState(inst);
  const v = Object.assign(v0, { w: inst.w, h: inst.h });
  drawFloor(inst, v);
  if (inst.gl && !inst.lost && inst.gpu && inst.model) drawModel(inst, v);
  else if (inst.gl && !inst.lost) { const gl = inst.gl; gl.viewport(0, 0, inst.glCanvas.width, inst.glCanvas.height); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT); }
  updatePins(inst, inst.model ? v : null);
}

function drawModel(inst, v) {
  const gl = inst.gl, g = inst.gpu, m = inst.model, o = inst.o;
  gl.viewport(0, 0, inst.glCanvas.width, inst.glCanvas.height);
  gl.clearColor(0, 0, 0, 0);
  gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
  gl.enable(gl.DEPTH_TEST);
  gl.depthFunc(gl.LEQUAL);
  gl.useProgram(g.prog);
  const s = m.scale, c = v.cosA, sn = v.sinA;
  // world = RotY(angle) * S * T(-offset)
  const model = new Float32Array([
    c * s, 0, -sn * s, 0, 0, s, 0, 0, sn * s, 0, c * s, 0,
    -(m.offset[0] * s) * c - (m.offset[2] * s) * sn,
    -(m.offset[1] * s),
    (m.offset[0] * s) * sn - (m.offset[2] * s) * c, 1,
  ]);
  gl.uniformMatrix4fv(g.u.uViewProj, false, Float32Array.from(v.vp));
  gl.uniformMatrix4fv(g.u.uModel, false, model);
  gl.uniformMatrix3fv(g.u.uNormalMat, false, new Float32Array([c, 0, -sn, 0, 1, 0, sn, 0, c]));
  gl.uniform1f(g.u.uExposure, clamp(o.exposure, 0, 8));
  gl.uniform3fv(g.u.uCam, v.eye);
  gl.uniform3fv(g.u.uKey, normalize3([-0.5, 0.8, 0.75]));
  gl.uniform3fv(g.u.uFill, normalize3([0.8, 0.15, 0.4]));
  gl.uniform1i(g.u.uTex, 0);
  for (const d of g.draws) {
    const mat = d.mat;
    gl.uniform4f(g.u.uBase, mat.base[0], mat.base[1], mat.base[2], mat.base[3]);
    gl.uniform1f(g.u.uMetal, mat.metallic * 0.85);
    gl.uniform1f(g.u.uRough, mat.roughness);
    gl.uniform3f(g.u.uEmissive, mat.emissive[0], mat.emissive[1], mat.emissive[2]);
    gl.uniform1f(g.u.uCutoff, mat.cutoff);
    gl.uniform1i(g.u.uAlphaMode, mat.alphaMode === 'MASK' ? 1 : mat.alphaMode === 'BLEND' ? 2 : 0);
    gl.uniform1i(g.u.uHasTex, d.tex ? 1 : 0);
    if (d.tex) { gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, d.tex); }
    if (mat.doubleSided) gl.disable(gl.CULL_FACE); else { gl.enable(gl.CULL_FACE); gl.cullFace(gl.BACK); }
    gl.bindVertexArray(d.vao);
    gl.drawElements(gl.TRIANGLES, d.count, gl.UNSIGNED_INT, 0);
  }
  gl.bindVertexArray(null);
}

function normalize3(a) { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; }

function drawFloor(inst, v) {
  const ctx = inst.ctx2d;
  if (!ctx) return;
  const dpr = inst.dpr;
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, inst.w, inst.h);
  const m = inst.model;
  if (!m) return;
  const o = inst.o, col = inst.colors;
  const rFoot = Math.max(0.35, m.rh * m.scale);
  if (o.shadow) {
    // soft contact shadow: stacked translucent ellipses on the ground plane
    ctx.fillStyle = col.shadow;
    const steps = 14;
    for (let i = 0; i < steps; i++) {
      const k = 1.18 - i * (0.88 / steps);
      ctx.globalAlpha = col.shadowOpacity * (0.55 / steps) * (1 + i * 0.12);
      ctx.beginPath();
      for (let j = 0; j <= 48; j++) {
        const t = j / 48 * Math.PI * 2;
        const p = project(v, Math.cos(t) * rFoot * k, 0, Math.sin(t) * rFoot * k);
        if (j === 0) ctx.moveTo(p.x, p.y); else ctx.lineTo(p.x, p.y);
      }
      ctx.closePath();
      ctx.fill();
    }
  }
  if (o.ring) {
    const R = Math.min(rFoot * 1.16 + 0.08, 1.2);
    ctx.strokeStyle = col.ink;
    ctx.lineCap = 'round';
    for (let i = 0; i < TICKS; i++) {
      const t = i / TICKS * Math.PI * 2;
      const major = i % MAJOR_EVERY === 0;
      const r2 = R * (major ? 1.07 : 1.035);
      const cx = Math.cos(t), sz = Math.sin(t);
      const a = project(v, cx * R, 0, sz * R), b = project(v, cx * r2, 0, sz * r2);
      // ticks on the far side of the ring are fainter
      const facing = sz;                                 // +z faces the camera
      ctx.globalAlpha = (major ? 0.8 : 0.5) * (0.35 + 0.65 * smoothstep(-1, 0.6, facing));
      ctx.lineWidth = major ? 1.6 : 1;
      ctx.beginPath(); ctx.moveTo(a.x, a.y); ctx.lineTo(b.x, b.y); ctx.stroke();
    }
    // dot at the model's front: local +z, which the turntable rotates by the current angle
    const fx = v.sinA, fz = v.cosA;
    const Rd = R * 1.14;
    const d = project(v, fx * Rd, 0, fz * Rd);
    ctx.globalAlpha = 1;
    ctx.fillStyle = col.accent;
    ctx.beginPath(); ctx.arc(d.x, d.y, 3.5, 0, Math.PI * 2); ctx.fill();
  }
  ctx.globalAlpha = 1;
}

// ---------------------------------------------------------------- OnAngle reporting

function reportAngle(inst) {
  if (!inst.o.reportAngle || !inst.dotnet || inst.state !== 'ready') return;
  const n = Math.floor(norm360(inst.angle)) % 360;
  if (n === inst.lastReported) return;
  const now = performance.now();
  const send = () => {
    clearTimeout(inst.reportTimer); inst.reportTimer = 0;
    if (inst.disposed || !inst.dotnet || inst.reportBusy) return;
    const cur = Math.floor(norm360(inst.angle)) % 360;
    if (cur === inst.lastReported) return;
    inst.lastReported = cur; inst.lastReportAt = performance.now(); inst.reportBusy = true;   // set before the call: it is async
    inst.dotnet.invokeMethodAsync('NotifyAngle', cur).catch(() => { }).finally(() => {
      inst.reportBusy = false;
      if (Math.floor(norm360(inst.angle)) % 360 !== inst.lastReported && !inst.reportTimer) inst.reportTimer = setTimeout(send, 80);
    });
  };
  if (now - inst.lastReportAt >= 80 && !inst.reportBusy) send();
  else if (!inst.reportTimer) inst.reportTimer = setTimeout(send, 90);
}
