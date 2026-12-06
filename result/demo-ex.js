/* 검사 결과 발송 = 예시 화면(?demo=ex, 앱 밖에서 열 때만 index.html이 이 파일을 싣는다)
   2026-11-30 유성 「예시 링크 둘은 12/10 까지 일회용 마감으로」 — 현아쌤 업무표 메모의 예시 링크.
   - 07 서버를 부르지 않는다: index.html call()이 맨 앞에서 RS_EX로 넘긴다(서명, 시트, 알림톡 0).
   - 아이, 선생님, 번호, 메일 = 전부 가명. 결과지 = demo/ 가짜 PDF(kr /result/demo/와 같은 파일).
   - 2026-12-11 0시(한국)부터 닫힘 = 화면 대신 「이 예시 링크는 닫혔어요」(index.html), 여기 응답도 auth.
   - 저장소(localStorage, sessionStorage)에 아무것도 안 쓴다. 새로 열면 처음 상태. */
(function(){
  var END = Date.parse('2026-12-11T00:00:00+09:00');
  var MI = '서류철 점검표(미추)', SG = '서류철 점검표(서구)', ND = '서류철 점검표(남동구)';
  function f(id, name, upd, sent){ return { id: id, name: name, upd: upd || '11/28 10:00', kb: 300, sent: sent || '' }; }
  function kb(label, center, svc, b6, teacher, stage, tab){ return { key: svc + '|' + label + '|' + b6, tab: tab || MI, svc: svc, label: label, name: label, b6: b6, center: center, teacher: teacher, end: '', stage: stage, b6ok: true }; }
  function as(a, b){ Object.keys(b).forEach(function(k){ a[k] = b[k]; }); return a; }
  function clone(x){ return JSON.parse(JSON.stringify(x)); }
  var S = {
    todo: [
      as(kb('김하나', '미추', '오감', '150301', '김선생', '사전'), { re: false, files: { result: [f('R1', '사정평가결과서_오감_김하나_150301.pdf')], pat: [f('P1', '부모양육태도검사_김하나_150301.pdf')] }, sends: [] }),
      as(kb('이도담', '미추', '오감', '220202', '김선생', '사전'), { re: false, files: { result: [f('R2', '사정평가결과서_오감_이도담.pdf')], pat: [f('P2', '부모양육태도검사_이도담.pdf')] }, sends: [] }),
      as(kb('박새봄', '서구', '오감', '230303', '이선생', '사전', SG), { re: false, files: { result: [f('R3', '사정평가결과서_오감_박새봄.pdf')], pat: [f('P3', '부모양육태도검사_박새봄.pdf')] }, sends: [] }),
      as(kb('최바다', '행복', '아청', '160505', '박선생', '사후', ND), { re: false, files: { result: [f('R4', '사후평가결과서_아청_최바다.pdf')], pat: [] }, sends: [] }),
      // 12-07 오래된 결과지 = 빨강 ! (저장된 지 5개월 — 체크 대신 카드가 열림, 「보내지 않을 때」 이 파일 지우기)
      as(kb('한소리', '미추', '오감', '210520', '이선생', '사전'), { re: false, old: 5, wait: 'result', files: { result: [], pat: [f('P5', '부모양육태도검사_한소리.pdf', '6/9 10:41')] }, sends: [] })
    ],
    chk: [{ id: 'X1', file: '사정평가결과서_오감_정하늘.pdf', at: '11/28 11:20', stage: '사전', svc: '오감', kind: 'result', name: '정하늘', why: 'same', fix: true,
      cands: [kb('정하늘', '미추', '오감', '210303', '김선생', '사전'), kb('정하늘', '서구', '오감', '200101', '이선생', '사전', SG)] }],
    sent: [as(kb('윤솔', '미추', '오감', '190202', '이선생', '사전'), { at: '11/24', atMs: Date.parse('2026-11-24T15:10:00+09:00'), st: '열어 봄', off: false, job: 'rsex1', n: 1,
      tl: [['보냄', '11/24 15:10'], ['카톡 받음', '11/24 15:20'], ['열어 봄', '11/24 18:20']], files: ['윤솔_사전검사_결과지.pdf'], link: '', pick: { result: 'S1' },
      now: { result: [f('S2', '사정평가결과서_오감_윤솔 (1).pdf', '11/28 09:00'), f('S1', '사정평가결과서_오감_윤솔.pdf', '11/24 09:00', '11/24')], pat: [] } })],
    phones: {
      '오감|김하나|150301': { p: '010-****-1234', why: '', m: 'hana@example.com', mw: '' },
      '오감|이도담|220202': { p: '010-****-2222', why: '', m: '', mw: '' },
      '오감|박새봄|230303': { p: '010-****-3333', why: '', m: '', mw: '' },
      '아청|최바다|160505': { p: '010-****-4444', why: '', m: '', mw: '' },
      '오감|윤솔|190202': { p: '010-****-5555', why: '', m: '', mw: '' },
      '오감|한소리|210520': { p: '010-****-8888', why: '', m: '', mw: '' },
      '오감|정하늘|210303': { p: '010-****-6666', why: '', m: '', mw: '' },
      '오감|정하늘|200101': { p: '010-****-7777', why: '', m: '', mw: '' }
    },
    jobs: {}, n: 1
  };
  function stamp(){ var d = new Date(Date.now() + 9 * 3600000); return (d.getUTCMonth() + 1) + '/' + d.getUTCDate() + ' ' + ('0' + d.getUTCHours()).slice(-2) + ':' + ('0' + d.getUTCMinutes()).slice(-2); }
  function day(){ var d = new Date(Date.now() + 9 * 3600000); return (d.getUTCMonth() + 1) + '/' + d.getUTCDate(); }
  function idOf(k){ return k.key + '#' + k.stage; }
  // 보낸 지 20초 = 「보호자가 받음」(실제는 배달 확인이 10분쯤 뒤)
  function age(){ S.sent.forEach(function(x){ if (x.st === '확인 중' && Date.now() - x.atMs > 20000) { x.st = '받음'; x.tl = x.tl.concat([['카톡 받음', stamp()]]); } }); }
  function pdf(kind){
    var n = kind === 'pat' ? '김하나_부모양육태도검사.pdf' : '김하나_사전검사_결과지.pdf';
    return fetch('demo/' + encodeURIComponent(n)).then(function(r){ return r.arrayBuffer(); }).then(function(ab){
      var u = new Uint8Array(ab), s = ''; for (var i = 0; i < u.length; i++) s += String.fromCharCode(u[i]); return btoa(s);
    });
  }
  function reply(b){
    var act = String(b.action || '');
    if (Date.now() >= END) return { ok: false, error: 'auth' };
    if (act === 'rs_find') return { ok: true, mode: 'live', lv: 3, kids: [] };
    if (act === 'rs_list') {
      age();
      var q = String(b.q || '').replace(/\s/g, '');
      if (q) return { ok: true, mode: 'live', todo: clone(S.todo.filter(function(k){ return k.label.indexOf(q) >= 0; })), chk: [], sent: clone(S.sent.filter(function(k){ return k.label.indexOf(q) >= 0; })), fileErr: '' };
      return { ok: true, mode: 'live', todo: clone(S.todo), chk: clone(S.chk), sent: clone(S.sent), fileErr: '', mv: 2, nw: 1 };
    }
    if (act === 'rs_phones') {
      var out = {}; (b.kids || []).forEach(function(k){ var key = k.svc + '|' + k.label + '|' + k.b6; out[key] = S.phones[key] || { p: '', why: '번호 없음', m: '', mw: '' }; });
      return { ok: true, phones: out };
    }
    if (act === 'rs_res') { var j = S.jobs[b.job]; return j ? { state: 'done', res: j } : { state: 'none' }; }
    if (act === 'rs_send') {
      var res = { ok: true, mode: 'live', talk: '보냄', phone: (S.phones[b.svc + '|' + b.label + '|' + b.b6] || {}).p || '' };
      S.jobs[b.job] = res;
      var ix = -1; S.todo.forEach(function(k, i){ if (ix < 0 && k.label === b.label && k.b6 === b.b6 && k.stage === b.stage) ix = i; });
      var k = ix >= 0 ? S.todo.splice(ix, 1)[0] : S.sent.filter(function(x){ return x.label === b.label && x.b6 === b.b6 && x.stage === b.stage; })[0];
      if (k) {
        var nowF = k.now || k.files, si = as(clone(k), { at: day(), atMs: Date.now(), st: '확인 중', off: false, job: b.job, n: 1, tl: [['보냄', stamp()]], files: (b.files || []).map(function(x){ return x + '.pdf'; }), link: '', pick: {}, now: nowF });
        S.sent = S.sent.filter(function(x){ return idOf(x) !== idOf(k); }).concat([si]);
      }
      return res;
    }
    if (act === 'rs_off') {
      var hit = S.sent.filter(function(x){ return x.job === b.job; })[0];
      if (!hit) return { ok: false, why: 'job' };
      var dup = !!hit.off; hit.off = true; hit.st = '닫음'; hit.tl = hit.tl.concat([['지난 링크 닫음', stamp()]]);
      return dup ? { ok: true, dup: true } : { ok: true };
    }
    if (act === 'rs_fix') {
      var c = S.chk.filter(function(x){ return x.id === b.id; })[0];
      if (!c) return { ok: false, why: 'gone' };
      S.chk = S.chk.filter(function(x){ return x !== c; });
      var to = c.cands.filter(function(x){ return b.to && x.tab === b.to.tab && x.label === b.to.label && x.b6 === b.to.b6; })[0];
      if (to) S.todo.push(as(clone(to), { re: false, files: { result: [f(c.id, c.file.replace('.pdf', '_' + to.b6 + '.pdf'))], pat: [] }, wait: 'pat', sends: [] }));
      return { ok: true, name: c.file };
    }
    if (act === 'rs_nowant') {
      var n0 = S.todo.filter(function(k){ return k.tab === b.tab && k.label === b.label && k.b6 === b.b6 && k.stage === b.stage; })[0];
      if (!n0) return { ok: false, why: 'kid' };
      S.todo = S.todo.filter(function(k){ return k !== n0; });
      return { ok: true };
    }
    if (act === 'rs_move' && b.ids) {   // 12-07 보낼 결과지 카드 지우기 = 고른 파일만 빼고, 파일이 다 빠진 카드는 목록에서
      var mk = S.todo.filter(function(k){ return k.tab === b.tab && k.label === b.label && k.b6 === b.b6 && k.stage === b.stage; })[0];
      if (!mk) return { ok: false, why: 'kid' };
      ['result', 'pat'].forEach(function(kd){ mk.files[kd] = (mk.files[kd] || []).filter(function(x){ return b.ids.indexOf(x.id) < 0; }); });
      if (!mk.files.result.length && !mk.files.pat.length) S.todo = S.todo.filter(function(k){ return k !== mk; });
      return { ok: true, moved: b.ids.slice() };
    }
    if (act === 'rs_move') {
      var m = S.chk.filter(function(x){ return x.id === b.id; })[0];
      if (!m) return { ok: false, why: 'gone' };
      S.chk = S.chk.filter(function(x){ return x !== m; });
      return { ok: true, name: m.file };
    }
    return { ok: false, error: 'action' };
  }
  window.RS_EX_END = END;
  window.RS_EX = function(body){
    return new Promise(function(res, rej){
      setTimeout(function(){
        var b = body || {};
        if (b.action === 'rs_file' && Date.now() < END) {
          var kind = /^P/.test(String(b.id || '')) ? 'pat' : 'result';
          pdf(kind).then(function(b64){ res({ ok: true, name: kind === 'pat' ? '부모양육태도검사.pdf' : '결과지.pdf', b64: b64 }); }, rej);
          return;
        }
        try { res(reply(b)); } catch (e) { rej(e); }
      }, (body && body.action) === 'rs_send' ? 900 : 300);
    });
  };
})();
