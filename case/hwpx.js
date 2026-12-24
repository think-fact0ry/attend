/* 상담일지 초안 → 한글(HWPX) 파일 (12-20 밤, 유성 「다운로드 폴더의 상담일지.hwpx 확인. 양식은 그대로」)
   틀 = case/form.hwpx — 유성이 12-24에 고쳐 준 서식(표 1개 일곱 줄: 제공회차 / 상세내용, 1~4회차, 「☐ 비고란」, 비고 빈칸. 소제목 굵게)에서 글, 작성자, 날짜, 미리보기 글을 비우고 압축 없이(stored) 다시 묶은 것.
   그래서 이 파일은 압축을 풀지 않는다: 묶음 목록(central directory)을 읽고, Contents/section0.xml의 회차 칸에 글만 넣어, 다시 압축 없이 묶는다.
   종이 한 장 = 회기 넷(틀의 표 하나). 넷을 넘으면 제목 문단과 표를 복사해 다음 쪽(pageBreak)으로.
   브라우저와 node(시험) 둘 다에서 돈다 — 바깥 라이브러리 0. */
(function(root){
  var CRC = (function(){ var t = new Uint32Array(256); for (var n = 0; n < 256; n++) { var c = n; for (var k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; } return t; })();
  function crc32(u){ var c = 0xFFFFFFFF; for (var i = 0; i < u.length; i++) c = CRC[(c ^ u[i]) & 255] ^ (c >>> 8); return (c ^ 0xFFFFFFFF) >>> 0; }
  var enc = function(s){ return new TextEncoder().encode(s); }, dec = function(u){ return new TextDecoder('utf-8').decode(u); };

  // 묶음 읽기 — 압축 없는 항목만(틀이 그렇게 만들어져 있다). 순서 그대로 돌려준다
  function unzipStored(buf){
    var u = new Uint8Array(buf), dv = new DataView(u.buffer, u.byteOffset, u.byteLength), e = -1;
    for (var i = u.length - 22; i >= 0; i--) if (dv.getUint32(i, true) === 0x06054b50) { e = i; break; }
    if (e < 0) throw new Error('HWPX_ZIP');
    var n = dv.getUint16(e + 10, true), p = dv.getUint32(e + 16, true), out = [];
    for (var k = 0; k < n; k++) {
      if (dv.getUint32(p, true) !== 0x02014b50) throw new Error('HWPX_ZIP');
      var meth = dv.getUint16(p + 10, true), csz = dv.getUint32(p + 20, true), nl = dv.getUint16(p + 28, true), xl = dv.getUint16(p + 30, true), cl = dv.getUint16(p + 32, true), lo = dv.getUint32(p + 42, true);
      var name = dec(u.subarray(p + 46, p + 46 + nl));
      if (meth !== 0) throw new Error('HWPX_DEFLATE ' + name);
      var ln = dv.getUint16(lo + 26, true), lx = dv.getUint16(lo + 28, true), st = lo + 30 + ln + lx;
      out.push({ name: name, data: u.slice(st, st + csz) });
      p += 46 + nl + xl + cl;
    }
    return out;
  }
  // 묶기 — 압축 없이. mimetype이 맨 앞이어야 한글이 HWPX로 안다(틀 순서를 그대로 지킨다)
  function zipStored(files){
    var parts = [], cen = [], off = 0, t = new Date(), dt = ((t.getFullYear() - 1980) << 9) | ((t.getMonth() + 1) << 5) | t.getDate(), tm = (t.getHours() << 11) | (t.getMinutes() << 5) | (t.getSeconds() >> 1);
    files.forEach(function(f){
      var nm = enc(f.name), d = f.data, c = crc32(d), h = new Uint8Array(30 + nm.length), v = new DataView(h.buffer);
      v.setUint32(0, 0x04034b50, true); v.setUint16(4, 20, true); v.setUint16(6, 0x0800, true); v.setUint16(8, 0, true); v.setUint16(10, tm, true); v.setUint16(12, dt, true);
      v.setUint32(14, c, true); v.setUint32(18, d.length, true); v.setUint32(22, d.length, true); v.setUint16(26, nm.length, true); v.setUint16(28, 0, true); h.set(nm, 30);
      var ce = new Uint8Array(46 + nm.length), w = new DataView(ce.buffer);
      w.setUint32(0, 0x02014b50, true); w.setUint16(4, 20, true); w.setUint16(6, 20, true); w.setUint16(8, 0x0800, true); w.setUint16(10, 0, true); w.setUint16(12, tm, true); w.setUint16(14, dt, true);
      w.setUint32(16, c, true); w.setUint32(20, d.length, true); w.setUint32(24, d.length, true); w.setUint16(28, nm.length, true); w.setUint32(42, off, true); ce.set(nm, 46);
      parts.push(h, d); cen.push(ce); off += h.length + d.length;
    });
    var csz = cen.reduce(function(a, b){ return a + b.length; }, 0), end = new Uint8Array(22), x = new DataView(end.buffer);
    x.setUint32(0, 0x06054b50, true); x.setUint16(8, files.length, true); x.setUint16(10, files.length, true); x.setUint32(12, csz, true); x.setUint32(16, off, true);
    var all = parts.concat(cen, [end]), size = all.reduce(function(a, b){ return a + b.length; }, 0), out = new Uint8Array(size), q = 0;
    all.forEach(function(b){ out.set(b, q); q += b.length; });
    return out;
  }

  var xesc = function(s){ return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/[\u0000-\u0008\u000b-\u001f]/g, ''); };
  // 맨 위 문단들(제목 + 빈 줄 둘 + 표)의 시작, 끝
  function tops(s){ var re = /<(\/?)hp:p\b[^>]*?(\/?)>/g, m, d = 0, L = []; while ((m = re.exec(s))) { if (m[1]) { d--; if (d === 0) L[L.length - 1].end = m.index + m[0].length; } else if (!m[2]) { if (d === 0) L.push({ start: m.index }); d++; } } return L; }
  // 상세내용 칸 = 글 문단들(줄마다 한 문단, 첫 줄 = 「미술치료: 활동」 — 화면 종이와 같게). 줄 배치(linesegarray)는 안 넣는다 = 한글이 열 때 다시 잰다
  function cellParas(lines, pp, cp, cp1){ return lines.map(function(t, i){ return '<hp:p id="2147483648" paraPrIDRef="' + pp + '" styleIDRef="23" pageBreak="0" columnBreak="0" merged="0"><hp:run charPrIDRef="' + (i ? cp : cp1) + '">' + (t ? '<hp:t>' + xesc(t) + '</hp:t>' : '') + '</hp:run></hp:p>'; }).join(''); }
  // 표 하나 채우기: rows = [{n, lines}] 넷까지(모자라면 그 칸은 회차 번호만, 글은 빈칸)
  function fillTable(tbl, rows, first, memo){
    var trs = tbl.split(/(?=<hp:tr>)/);   // [0] = 표 머리, [1] = 제공회차/상세내용, [2..5] = 회차, [6] = ☐ 비고란, [7] = 비고 칸
    for (var i = 0; i < 4; i++) {
      var tr = trs[2 + i], r = rows[i], no = r ? r.n : first + i;
      tr = tr.replace(/<hp:t>\d+회차<\/hp:t>/, '<hp:t>' + no + '회차</hp:t>');
      var tcs = tr.split(/(?=<hp:tc )/), c = tcs[2];   // [1] = 회차 칸, [2] = 상세내용 칸
      var pm = /<hp:p [^>]*paraPrIDRef="(\d+)"/.exec(c), cs = c.match(/<hp:run charPrIDRef="\d+"/g).map(function(x){ return x.replace(/\D/g, ''); });   // 틀 칸의 첫 문단 = 소제목(굵게), 둘째 = 본문
      var a = c.indexOf('<hp:subList'), b = c.indexOf('>', a) + 1, z = c.indexOf('</hp:subList>');
      tcs[2] = c.slice(0, b) + cellParas(r && r.lines.length ? r.lines : [''], pm[1], cs[1], cs[0]) + c.slice(z);
      trs[2 + i] = tcs.join('');
    }
    if (memo) {   // 비고 = 틀 빈칸의 문단 꼴 그대로(가운데), 줄마다 한 문단
      var m = trs[7], p = m.slice(m.indexOf('<hp:p '), m.indexOf('</hp:subList>')), pp = /paraPrIDRef="(\d+)"/.exec(p)[1], cp = /charPrIDRef="(\d+)"/.exec(p)[1];
      trs[7] = m.replace(p, function(){ return cellParas(String(memo).split(/\r?\n/), pp, cp, cp); });
    }
    return trs.join('');
  }
  // pages = [{first, rows:[{n, lines:[…]}], memo}] → 새 section0.xml
  function fillSection(xml, pages){
    var L = tops(xml); if (L.length < 2) throw new Error('HWPX_FORM');
    var head = xml.slice(0, L[0].start), tail = xml.slice(L[L.length - 1].end), body = xml.slice(L[0].start, L[L.length - 1].end);
    var tIdx = -1; L.forEach(function(t, i){ if (xml.slice(t.start, t.end).indexOf('<hp:tbl') >= 0) tIdx = i; }); if (tIdx < 0) throw new Error('HWPX_FORM');
    var titleP = xml.slice(L[0].start, L[0].end);
    var out = '';
    pages.forEach(function(pg, pi){
      var chunk = body;
      if (pi > 0) {   // 다음 쪽: 제목 문단에서 쪽 설정(secPr), 단 설정, 책갈피를 빼고 쪽 나눔
        var t2 = titleP.replace(/<hp:run charPrIDRef="\d+"><hp:secPr[\s\S]*?<\/hp:run>/, '').replace(/<hp:run charPrIDRef="\d+"><hp:ctrl><hp:fieldBegin[\s\S]*?<\/hp:run>/, '').replace(/pageBreak="0"/, 'pageBreak="1"').replace(/ id="\d+"/, ' id="2147483648"');
        chunk = t2 + body.slice(titleP.length);
        chunk = chunk.replace(/<hp:tbl id="(\d+)"/, function(m, id){ return '<hp:tbl id="' + (+id + pi) + '"'; });
      }
      var a = chunk.indexOf('<hp:tbl'), z = chunk.indexOf('</hp:tbl>') + 9;
      chunk = chunk.slice(0, a) + fillTable(chunk.slice(a, z), pg.rows, pg.first, pg.memo) + chunk.slice(z);
      out += chunk;
    });
    return head + out + tail;
  }
  // 틀(ArrayBuffer) + 쪽들 → 새 HWPX(Uint8Array)
  function build(formBuf, pages){
    var files = unzipStored(formBuf);
    return zipStored(files.map(function(f){
      if (f.name === 'Contents/section0.xml') return { name: f.name, data: enc(fillSection(dec(f.data), pages)) };
      if (f.name === 'Preview/PrvText.txt') return { name: f.name, data: enc('상담일지') };
      return f;
    }));
  }
  var api = { build: build, unzipStored: unzipStored, zipStored: zipStored, fillSection: fillSection, crc32: crc32 };
  if (typeof module !== 'undefined' && module.exports) module.exports = api; else root.HWPX = api;
})(this);
