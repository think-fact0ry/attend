/**
 * 근태엔진 — 순수 파생 계산 (GAS API 0 의존 → node로 단위테스트 가능).
 * 설계 정본 = docs/4_설계_2026-07-14_근태관리_시스템설계.md §4.
 *
 * 원칙: 근태이력(append-only 이벤트)이 단일 진실. 잔여 연차·소정 미달 차감·미승인 연장·개근은
 *       전부 여기서 "읽을 때" 파생한다(확정 불가 판정을 행으로 박지 않음 — 재출근·익일 보정으로 사후 변동).
 *
 * 이벤트 형태: { at:ISO, emp, date:'YYYY-MM-DD', type, val, src, flag, cid }
 *   src = 출처. 등록 출퇴근 PC면 기기 id, 폰(그 외)이면 'phone' — 퇴근류에서 remoteOut 판정에 쓴다(21차).
 *   출근/퇴근      val='HH:MM:SS'
 *   보정퇴근       val='HH:MM' (flag='보정')
 *   연차/병가      val={hours:4|2, half:'front'|'back'|''}  (병가=즉시 확정, 사후 등록 허용)
 *   부여           val={hours:N, note}           (보너스 연차 — 관리자)
 *   근무일변경     val={off:'YYYY-MM-DD', on:'YYYY-MM-DD'}  (스왑 — on날짜가 off날짜의 시각을 물려받음)
 *   정정           val={target:'YYYY-MM-DD', in:'HH:MM'|null, out:'HH:MM'|null, note} (그 날 도장을 통째 대체)
 *   연장           val={what:'전화 대응'|'방문 대응'|'급한 서류'} (C안 「더 일할게요」 — ASK_FROM부터 이게 있는 날만 넘긴 시간이 연장, 2026-11-04)
 *   휴가근무       val={} (반차 날 남은 소정을 채운 뒤 「더 일할게요」 — 더 일한 만큼 반차를 돌려준다, 연장 아님. 2026-11-05)
 *
 * ── 승인 플로우 v6 (2026-07-21, docs/4 §10) — 상태 저장 없이 전부 파생 ──
 *   신청           val={rid, kind:'연차', hours:4|2, half:'front'|'back'|''} date=휴가일
 *                  병가 표시(mark, 2026-12-20) = val={rid, kind:'병가', mark:true, hours:0, hold?} — 「아파서 일찍 갔어요」:
 *                  그날 못 채운 분(소정 미달)에 「병가」 이름만 붙인다. 돈(차감·무급·개근)은 그대로, 휴가(leaves)에 안 든다.
 *                  → 활성(반려·취소 아님)이면 즉시 차감. 반려·취소=파생 재계산이 곧 복원.
 *   승인/반려/취소 val={target:rid, memo?}       (반려 memo=유성 원문)
 *   외부근무       val={place:'행복센터'|'사무실'} (그 날 소정근로 자동 인정·개근 유지·지각 없음. place 없는 구 이벤트=행복센터)
 *   반려확인       val={target:rid}              (반려 시트 [확인했어요] — 미확인분만 표시)
 *   통보           val={target:rid, kind:'자동확정'} (카톡 dedup 마커 — 상태 아님)
 *   자동 확정 = 파생 판정: now ≥ 휴가 시작(하루·앞반차=시업, 뒤반차=종업−2h) && 미처리 → 확정.
 *   시간 트리거 없음(코어 원칙 — 저장하지 않고 읽을 때 계산).
 *
 * settings: { emp, name, schedule:{'1':['11:00','15:00'],...}(0=일…6=토), graceMin:5(지각 판정+미달 오차 공통),
 *             holidays:['YYYY-MM-DD',…], accrualFrom:'2026-08', anchor:'2025-10-01',
 *             schedHist:[{from:'YYYY-MM-DD', schedule:{…}}](옵션, 2026-12-20 — 근무 시간을 바꾼 날부터 새 시간: 그 날짜에
 *             from이 가장 늦은 칸을 쓴다. from 앞 날짜 = 첫 칸. 없으면 schedule 하나로 모든 날짜를 센다 = 옛 동작) ,
 *             startFrom:'YYYY-MM-DD'(옵션 — 근태 시작일, 관리자 설정. 그 전 날짜는 근무일 자체가 아님:
 *             도입 전 테스트 도장·런치 지연분이 결근·미기록·부족분 차감을 오염시키지 않게. 미설정=기존 동작) }
 *
 * ── 하루의 정의 (2026-07-24 유성 확정 — 재론 금지, docs/4 §13-8) ──
 *   하루의 기준은 "몇 시에 왔는가"가 아니라 **"소정근로 시간을 채웠는가"**다.
 *   - 채우는 방법은 본인 자유: 늦게 왔으면 늦게까지, 중간에 나갔으면 돌아와서(그날 안에서만).
 *   - 못 채운 분(=소정 미달)만 연차에서 채운다. 사유는 '지각'이 아니라 '소정 미달'.
 *   - 연차도 없으면 그 분만 무급.
 *   - 지각 자체는 어떤 차감도 만들지 않는다(색·카운트만) — 채우면 미달이 0이 되니까.
 *   - 오차 허용 = graceMin(5분). 지각 판정과 미달 계산에 **같은 숫자**를 쓴다(규칙 하나).
 *     허용치 이하=0, 초과하면 전체(6분 미달=6분 차감 — 지각 판정과 동일한 임계 방식).
 *   - 미승인 연장만은 2026-11-01부터 따로 10분(OT_MIN — 10분 이상이면 전부, 9분까지 0). 그 전 날은 위 5분 규칙.
 *   - ASK_FROM(2026-11-06 — 처음 11-16, 11-06에 「오늘 근무분부터」로 당김)부터는 「더 일할게요」(연장 기록)가 있는 날만 연장, 없으면 머문 시간(stayMin, 근무 아님).
 *     누른 날은 1분부터 다 센다(2026-11-05 — 10분 규칙은 안 누른 날의 머문 시간 표시에만 남는다).
 *   - 반차 날(ASK_FROM부터): 남은 소정(소정 − 반차)을 채운 뒤 「더 일할게요」(휴가근무 또는 연장 기록)면 더 일한 만큼 반차를 돌려준다
 *     (leaveBackMin, 반차 시간까지). 소정을 넘긴 분은 그날 연장 기록이 있을 때만 연장(위와 같음). 안 누르면 반차 그대로, 넘긴 분은 머문 시간.
 *     하루 연차(반차 아님)는 돌려주지 않는다 — 그날 출근한 분은 머문 시간으로 월마감에 보인다(2026-11-05).
 *   - 반차 취소(2026-12-25 유성 「반차를 취소할게요 = 평소근무 하고 반차 되돌아가는 것」): 반차 날 휴가근무 기록 = 그날 반차를 취소한 것.
 *     그날은 반차 없는 보통 날로 셈한다(leaveMin 0 → 미달, 5분 유예, 머문 시간이 보통 날과 같음, 반차 차감은 누른 순간 전부 돌려줌).
 *     지각 기준만 신청한 반차를 따른다(앞반차 날 13시 출근은 지각 아님). leaveReqMin = 신청한 분. 옛 연장 기록만 있는 날은 위 돌려받기 그대로.
 *   적법 근거: 취업규칙에 "지각·조퇴·외출 누계를 연차에서 계산"을 두는 것은 노사 특약으로 유효(고용노동부).
 *     위법한 건 "지각 N회=결근 1일" 쪽. ⚠️이 정의는 취업규칙 문언이 있어야 적법 — 문언 트랙은 별도(백로그).
 *
 * ⚖️ 법리 가드(코드 불변):
 *   - 지각은 어떤 공제·차감도 만들지 않는다(카운트만). "지각 N회=결근/연차차감" 로직 영구 금지(법무 811-4808).
 *   - 연차 신청은 이미 발생분+보너스 한도 내에서만(미발생 선사용 하드 차단 — §60⑤).
 *   - 병가·소정 미달은 잔여 연차까지만 차감, 초과분은 무급(unpaidMin)으로만 집계.
 */
var AttEngine = (function () {
  var DAY_MS = 24 * 60 * 60 * 1000;
  var MONTH_GRANT_MIN = 240;      // 월 개근 시 4시간(하루치)
  var SRC_PHONE = 'phone';        // 출처 열 규약(21차) — 등록 출퇴근 PC가 아닌 곳에서 남긴 퇴근. Code.js `_punch_`/`_amend_`와 같은 문자열
  var EXT_PLACE_DEFAULT = '행복센터'; // 외부근무 place 없는 구 이벤트(21차 전)=행복센터
  var LOT_LIFE_MONTHS = 12;       // 발생 월부터 1년 사용
  // 미승인 연장 기준(2026-11-02 유성 「5분은 좀 애매하다. 10분부터로」) — 지각·소정 미달 오차(graceMin 5분)와 따로 둔다.
  //   OT_FROM 날부터: 넘긴 분이 OT_MIN(10) 이상이면 전부, 9분까지는 0.
  //   그 전 날은 옛 규칙(graceMin 이하 0, 6분부터 전부) 그대로 — 지난 달 기록의 숫자를 바꾸지 않으려고(파생이라 안 가르면 지난 날까지 다시 셈).
  var OT_MIN = 10;
  var OT_FROM = '2026-11-01';
  // 늦은 퇴근 C안(2026-11-04 유성 「권장대로」 — 화면 정본 prototype/19_근태_늦은퇴근_연장확인_4방향_프리뷰.html, 근거는 비공개 Code.js `_more_`·`_overLine_` 주석).
  //   ASK_FROM 날부터: 소정을 채운 순간 위젯이 「퇴근하기 / 더 일할게요」를 한 번 묻는다(코드 불변 「실시간 경고 0」의 예외 1개).
  //   넘긴 시간은 그날 「연장」 기록(더 일할게요 = 정해 둔 목록 전화 대응·방문 대응·급한 서류)이 있을 때만 연장,
  //   없으면 「머문 시간」(stayMin — 근무로 세지 않음, 월마감에 보이기만).
  //   2026-11-05 유성 「권장대로」: 누른 날은 넘긴 분을 1분부터 다 센다(9분 = 0, 10분 = 10분이던 문턱을 뺌 — 근거는 19 CLAUDE.md ⏰ 줄).
  //   OT_MIN 10분은 안 누른 날의 머문 시간에만 남는다(몇 분 늦게 찍힌 날까지 월마감에 다 올리지 않으려고).
  //   그 전 날은 위 OT_FROM 규칙(미승인 연장 = 플래그만) 그대로 — 파생이라 안 가르면 지난 날까지 다시 센다.
  //   ⚠️이 파일은 attend(공개 레포)에 복사된다 — 계약·규정 조문·인사 문서 이름은 여기 쓰지 않는다.
  //   2026-11-06 유성 「라이브는 오늘 근무분부터」: 11-16 → 11-06(금). 11/5까지는 위 OT_FROM 규칙 그대로(바꾼 날 11월 숫자 불변 확인).
  var ASK_FROM = '2026-11-06';
  var MORE_WHAT = ['전화 대응', '방문 대응', '급한 서류'];   // 위젯·앱 칸 3개와 같은 글자(서버가 이 목록 밖은 거절)

  // ── 시간 유틸 (전부 문자열 연산 — 타임존 함정 회피) ──
  function pad2(n) { return (n < 10 ? '0' : '') + n; }
  function ymd(d) { return d.getFullYear() + '-' + pad2(d.getMonth() + 1) + '-' + pad2(d.getDate()); }
  function parseYmd(s) { var p = s.split('-'); return new Date(+p[0], +p[1] - 1, +p[2]); }
  function addDays(s, n) { var d = parseYmd(s); d.setDate(d.getDate() + n); return ymd(d); }
  function weekday(s) { return parseYmd(s).getDay(); }
  function toMin(hm) { if (!hm) return null; var p = String(hm).split(':'); return (+p[0]) * 60 + (+p[1]); } // 초는 버림(유예 판정은 분 단위, 2:59까지 정상=시업+2분대까지)
  function toMinSec(hms) { if (!hms) return null; var p = String(hms).split(':'); return (+p[0]) * 3600 + (+p[1]) * 60 + (+(p[2] || 0)); }
  function fmtMin(min) { // 표시용 "N시간 M분"
    var h = Math.floor(min / 60), m = min % 60;
    if (h && m) return h + '시간 ' + m + '분';
    if (h) return h + '시간';
    return m + '분';
  }
  function ymOf(dateStr) { return dateStr.slice(0, 7); }
  function firstOfNextMonth(ym) { var y = +ym.slice(0, 4), m = +ym.slice(5, 7); m++; if (m > 12) { m = 1; y++; } return y + '-' + pad2(m) + '-01'; }
  function addMonths(dateStr, n) {
    var y = +dateStr.slice(0, 4), m = +dateStr.slice(5, 7), d = +dateStr.slice(8, 10);
    m += n; while (m > 12) { m -= 12; y++; } while (m < 1) { m += 12; y--; }
    var last = new Date(y, m, 0).getDate(); if (d > last) d = last;
    return y + '-' + pad2(m) + '-' + pad2(d);
  }
  function cmpYm(a, b) { return a < b ? -1 : a > b ? 1 : 0; }
  function monthDates(ym) {
    var y = +ym.slice(0, 4), m = +ym.slice(5, 7), n = new Date(y, m, 0).getDate(), out = [];
    for (var i = 1; i <= n; i++) out.push(ym + '-' + pad2(i));
    return out;
  }

  // ── 정정 반영: 채운 칸만 그 날짜 도장을 대체(빈 칸=기존 유지). 여러 정정은 누적 merge ──
  //    T0-1(2026-07-24): 통째 대체였을 때 "퇴근만 고치려 퇴근 칸만 채우면 출근이 사라져 결근→개근 붕괴→연차 증발".
  //    이제 out만 채우면 출근은 원래 도장 유지. 누적이라 나중 정정이 앞 정정을 덮지 않고 합쳐진다.
  function corrections(events) {
    var map = {};
    for (var i = 0; i < events.length; i++) {
      var e = events[i];
      if (e.type !== '정정' || !e.val || !e.val.target) continue;
      var prev = map[e.val.target] || {};
      map[e.val.target] = {
        in: (e.val.in != null && e.val.in !== '') ? e.val.in : prev.in,
        out: (e.val.out != null && e.val.out !== '') ? e.val.out : prev.out
      };
    }
    return map;
  }

  // ── 신청 인덱스: rid → { ev, decision, memo, decidedAt, acked, notifiedAuto } ──
  function requestIndex(events) {
    var map = {};
    for (var i = 0; i < events.length; i++) {
      var e = events[i];
      if (e.type === '신청' && e.val && e.val.rid) {
        map[e.val.rid] = { ev: e, decision: null, memo: '', decidedAt: '', acked: false, notifiedAuto: false };
      }
    }
    for (var j = 0; j < events.length; j++) {
      var d = events[j];
      var t = d.val && d.val.target, r = t && map[t];
      if (!r) continue;
      if (d.type === '승인' || d.type === '반려' || d.type === '취소') { r.decision = d.type; r.memo = String(d.val.memo || ''); r.decidedAt = kstDateOfAt(d.at, d.date); r.by = d.src || ''; }   // 12-26: 처리한 날(at) — 옛 판은 d.date(쉬는 날)라 「승인 12/29」가 승인한 날처럼 보였다
      else if (d.type === '반려확인') r.acked = true;
      else if (d.type === '통보') r.notifiedAuto = true;
    }
    return map;
  }
  // 기록 시각(at = UTC ISO) → 서울 날짜. at이 없거나 못 읽으면 fallback(옛 꼴 이벤트, 시험 픽스처)
  function kstDateOfAt(at, fallback) {
    var t = Date.parse(String(at || ''));
    if (isNaN(t)) return fallback;
    return new Date(t + 9 * 3600 * 1000).toISOString().slice(0, 10);
  }
  function reqActive(rec) { return rec.decision !== '반려' && rec.decision !== '취소'; }
  // 병가 신청(12-20): 오늘 아닌 병가는 `신청` + val.kind '병가'. hold = 확인 뒤 확정(모레 이후, 지난날 — 자동 확정 없음)
  function reqSick(val) { return !!val && val.kind === '병가'; }
  // 병가 표시(12-20 「아파서 일찍 갔어요」) — 시간을 고르지 않고 그날 못 채운 분에 이름만 붙인다(휴가 아님, 차감 줄도 안 만듦)
  function reqMark(val) { return reqSick(val) && !!val.mark; }
  function reqKind(val) { return reqSick(val) ? '병가' : (val.hours === 2 ? '반차' : '연차'); }
  function reqHalf(val) { // 구 이벤트는 half를 start 필드에 담았음('front'|'back') — 둘 다 허용
    var h = val.half || val.start || '';
    return (h === 'front' || h === 'back') ? h : '';
  }
  // 휴가 시작(분): 하루·앞반차=시업 / 뒤반차=종업−차감시간 (유성 07-21: 시업+2h 파생 — 스케줄 추종)
  function leaveStartMin(plan, hours, half) {
    if (half === 'back' && hours < 4) return toMin(plan.end) - hours * 60;
    return toMin(plan.start);
  }
  // 신청 상태(파생): 대기 / 승인 / 자동확정 / 반려 / 취소
  //   자동확정 = 시작 시각 도달 && 미처리. nowHms 없이 오늘 날짜면 보수적으로 '대기'(차감엔 영향 없음 — 활성이면 차감).
  function reqStatus(rec, settings, swaps, todayStr, nowHms) {
    if (rec.decision) return rec.decision;
    if (rec.ev.val && rec.ev.val.hold) return '대기';   // 확인 뒤 확정 병가 = 사람이 정할 때까지 대기(시업이 지나도, 지난날이어도)
    var d = rec.ev.date;
    var plan = dayPlan(d, settings, swaps);
    if (d < todayStr) return '자동확정';
    if (d === todayStr && plan.work && nowHms != null) {
      var startMin = leaveStartMin(plan, rec.ev.val.hours, reqHalf(rec.ev.val));
      if (Math.floor(toMinSec(nowHms) / 60) >= startMin) return '자동확정';
    }
    return '대기';
  }
  function fmtHm(min) { return pad2(Math.floor(min / 60)) + ':' + pad2(min % 60); }
  // 신청 전체 목록(카드·관리자·알림 스윕 공용)
  function listRequests(events, settings, todayStr, nowHms) {
    var swaps = swapOverrides(events, settings);
    var idx = requestIndex(events), corr0 = null;
    var out = Object.keys(idx).map(function (rid) {
      var r = idx[rid];
      var v = r.ev.val;
      var plan = dayPlan(r.ev.date, settings, swaps);
      var startMin = plan.work ? leaveStartMin(plan, v.hours, reqHalf(v)) : null;
      return {
        rid: rid, date: r.ev.date, hours: v.hours, half: reqHalf(v),
        kind: reqKind(v), sick: reqSick(v), mark: reqMark(v), hold: !!v.hold, auto: r.by === 'auto', from: v.from || '',   // from = 연차를 바꾼 병가(본인 취소 시한 = 연차와 같음)   // auto = 내일 병가, 병가로 바꾸기의 바로 승인(사람 승인 아님 — 「확인됐어요」 알림 대상 아님)
        status: reqStatus(r, settings, swaps, todayStr, nowHms),
        memo: r.memo, decidedAt: r.decidedAt, acked: r.acked, notifiedAuto: r.notifiedAuto,
        reqAt: r.ev.at, startHm: startMin != null ? fmtHm(startMin) : null,
        markMin: reqMark(v) ? dayStatus(r.ev.date, events, settings, swaps, corr0 || (corr0 = corrections(events)), todayStr, null).deficitMin : 0   // 병가 표시 = 그날 못 채운 분(이름이 붙는 분)
      };
    });
    out.sort(function (a, b) { return a.date < b.date ? -1 : a.date > b.date ? 1 : 0; });
    return out;
  }

  // ── 그 날짜의 요일별 근무 시간(12-20 유성 「바꾼 날부터」) — schedHist가 있으면 from이 그 날짜 이하인 마지막 칸,
  //    그 날짜가 첫 칸보다 앞이면 첫 칸(시작 전 날짜도 무언가는 돌려준다). 없으면 settings.schedule(옛 동작 = 지난 날까지 새 시간).
  function schedFor(settings, dateStr) {
    var h = settings.schedHist;
    if (!h || !h.length) return settings.schedule;
    var pick = h[0].schedule;
    for (var i = 0; i < h.length; i++) if (h[i].from <= dateStr) pick = h[i].schedule;
    return pick || settings.schedule;
  }
  // ── 스왑: 근무일변경 이벤트 → 날짜 오버라이드 맵 ──
  //    off 날짜=휴무 강제, on 날짜=근무 강제(+off 날짜의 요일 시각을 물려받음 — "시간도 함께 이동")
  function swapOverrides(events, settings) {
    var map = {};
    for (var i = 0; i < events.length; i++) {
      var e = events[i];
      if (e.type !== '근무일변경' || !e.val) continue;
      var offTimes = schedFor(settings, e.val.off)[String(weekday(e.val.off))] || null;
      map[e.val.off] = { work: false };
      map[e.val.on] = { work: true, times: offTimes };
    }
    return map;
  }

  // ── 하루 계획: 근무일인가, 몇 시부터 몇 시인가 ──
  //    우선순위: 스왑 > 공휴일(회사 휴무) > 요일 스케줄
  function dayPlan(dateStr, settings, swaps) {
    if (settings.startFrom && dateStr < settings.startFrom) return { work: false, why: '시작전' }; // 결근·개근·차감·캘린더 전 파생이 이 한 곳으로 일관
    var sw = swaps[dateStr];
    if (sw) {
      if (!sw.work) return { work: false, why: '스왑휴무' };
      var t = sw.times || schedFor(settings, dateStr)[String(weekday(dateStr))];
      if (!t) return { work: false, why: '스왑시각없음' };
      return { work: true, start: t[0], end: t[1], planMin: toMin(t[1]) - toMin(t[0]), why: '스왑근무' };
    }
    if (settings.holidays.indexOf(dateStr) >= 0) return { work: false, why: '공휴일' };
    var times = schedFor(settings, dateStr)[String(weekday(dateStr))];
    if (!times) return { work: false, why: '휴무일' };
    return { work: true, start: times[0], end: times[1], planMin: toMin(times[1]) - toMin(times[0]), why: '소정' };
  }

  // ── 하루 상태: 구간·지각·부족분·연장·미체크 ──
  //    todayStr = 서버 기준 오늘. dateStr < todayStr 이어야 '마감된 날'(부족분 확정).
  function dayStatus(dateStr, events, settings, swaps, corr, todayStr, nowHms) {
    var plan = dayPlan(dateStr, settings, swaps);
    var reqIdx = requestIndex(events);
    var ins = [], outs = [], leaves = [], amended = false, external = false;
    // remoteOut = 등록된 출퇴근 PC가 아닌 곳(폰)에서 남긴 퇴근. 출처 열 src === SRC_PHONE 규약(Code.js `_punch_`/`_amend_`가 심는다).
    //   21차(2026-07-28 유성): 퇴근은 어디서든 남길 수 있게 열되, 어디서 남겼는지는 캘린더·월마감에 보이게 한다.
    var remoteOut = false, extPlace = '', more = null, workLeave = null, sickMark = null;
    for (var i = 0; i < events.length; i++) {
      var e = events[i];
      if (e.date !== dateStr) continue;
      if (e.type === '연장') { if (!more) more = { what: (e.val && e.val.what) || '', at: e.at }; continue; }   // C안 「더 일할게요」 — 그날 첫 기록(두 번 눌러도 하나)
      if (e.type === '휴가근무') { if (!workLeave) workLeave = { at: e.at }; continue; }                        // 반차 날 「더 일할게요」(11-05) — 연장이 아니라 반차를 돌려받는 기록
      if (e.type === '출근') ins.push(e.val);
      else if (e.type === '퇴근') { outs.push(e.val); if (e.src === SRC_PHONE) remoteOut = true; }
      else if (e.type === '보정퇴근') { outs.push(e.val + ':00'); amended = true; if (e.src === SRC_PHONE) remoteOut = true; }
      else if (e.type === '연차' || e.type === '병가') leaves.push({ type: e.type, hours: e.val.hours, half: reqHalf(e.val), pending: false });
      else if (e.type === '외부근무') { external = true; extPlace = (e.val && e.val.place) || EXT_PLACE_DEFAULT; } // place 없는 구 이벤트=행복센터(21차 전)
      else if (e.type === '신청' && e.val && e.val.rid && reqIdx[e.val.rid] && reqActive(reqIdx[e.val.rid])) {
        var st6 = reqStatus(reqIdx[e.val.rid], settings, swaps, todayStr, nowHms);
        if (reqMark(e.val)) { if (!sickMark) sickMark = { rid: e.val.rid, pending: st6 === '대기' }; continue; }   // 병가 표시 = 휴가 아님(넣으면 미달이 사라진다) — 그날 미달에 이름만
        leaves.push({ type: reqKind(e.val), hours: e.val.hours, half: reqHalf(e.val), pending: st6 === '대기', rid: e.val.rid });
      }
    }
    if (external) { // 외부 근무(행복센터 셀프체크) = 소정근로 자동 인정·개근 유지·지각 없음(§10.14·16)
      return {
        date: dateStr, plan: plan, segments: [], open: null, firstIn: null, lastOut: null,
        workedMin: plan.work ? plan.planMin : 0, late: false, lateMin: 0, leaves: [], leaveMin: 0, leaveReqMin: 0, leaveCanceled: false,
        amended: false, missingOut: false, absent: false, deficitMin: 0, overtimeMin: 0, offdayMin: 0, stayMin: 0, more: null,
        workLeave: null, leaveBackMin: 0, sickMark: null, sickMarkMin: 0,
        closed: dateStr < todayStr, external: true, externalPlace: extPlace, remoteOut: false,
        shownMin: plan.work ? plan.planMin : 0   // 외부근무 = 소정 그대로(아래 shownCapOf 밖)
      };
    }
    var c = corr[dateStr];
    if (c) { // 정정=채운 칸만 대체(빈 칸=원래 도장 유지 — T0-1 출근 실수 삭제 방지)
      if (c.in) ins = [c.in + ':00'];
      if (c.out) { outs = [c.out + ':00']; remoteOut = false; } // 관리자가 시각을 확인·정정했으면 '밖에서 남김' 표시는 소멸(정정이 최종 진실)
    }
    ins.sort(); outs.sort();
    // 구간 짝짓기: in[i] ↔ 그 뒤 첫 out. 남는 in=열린 구간.
    var segs = [], oi = 0, open = null;
    for (var k = 0; k < ins.length; k++) {
      while (oi < outs.length && toMinSec(outs[oi]) < toMinSec(ins[k])) oi++;
      if (oi < outs.length) { segs.push([ins[k], outs[oi]]); oi++; }
      else open = ins[k];
    }
    /* 근무 시간 = **분 단위**(초 버림, 2026-08-04 유성 확정 — 현아쌤 "15:06 적었는데 3시간 59분").
       구판은 여기서만 초로 셌다. 도장에는 초가 붙는데(11:06:**40**) 손으로 적는 퇴근은 15:06:**00**이라,
       같은 분을 적어도 40초가 모자라 늘 1분씩 덜 나왔다 — 회사 PC 정상 근무일도 대부분 '3시간 59분'이 된다.
       더 나쁜 건 **판정이 안 보이는 초에 좌우된 것**: 11:05:00 출근이면 미달 5분(오차 이내=차감 0),
       11:05:**40**이면 미달 6분(오차 초과=**6분 전체 차감**) — 화면엔 둘 다 "11:05 출근"이라 이유를 알 길이 없다.
       ⇒ 지각 판정이 이미 분으로 세고 있었으므로(아래 `inMin`) 같은 단위로 통일한다. `toMin`이 초를 버린다.
       원장의 원본 기록은 초까지 그대로 두고 **판정만** 분으로 본다(§48 기록은 손대지 않음). */
    var workedMin = 0;
    for (var s = 0; s < segs.length; s++) workedMin += toMin(segs[s][1]) - toMin(segs[s][0]);
    var isToday = dateStr === todayStr;
    if (open && isToday && nowHms) workedMin += Math.max(0, toMin(nowHms) - toMin(open));

    var firstIn = ins.length ? ins[0] : null;
    var late = false, lateMin = 0;
    if (plan.work && firstIn) {
      // 앞반차(연차·병가 공통)면 지각 기준이 반차 끝(시업+차감시간)으로 이동(§10.16)
      var lateBase = toMin(plan.start);
      for (var lb = 0; lb < leaves.length; lb++) {
        var lv = leaves[lb];
        if (lv.hours < 4 && lv.half === 'front') lateBase = Math.max(lateBase, toMin(plan.start) + lv.hours * 60);
      }
      var inMin = Math.floor(toMinSec(firstIn) / 60);            // 초 버림 → 기준+3분(=+2:59까지) 정상
      if (inMin >= lateBase + settings.graceMin) { late = true; lateMin = inMin - lateBase; }
    }
    var leaveMin = 0;
    for (var l = 0; l < leaves.length; l++) leaveMin += leaves[l].hours * 60;
    if (plan.work) leaveMin = Math.min(leaveMin, plan.planMin);
    // 반차 취소(12-25, 위 머리 주석) — 지각 기준(위 lateBase)은 신청한 반차로 이미 셈했다. 여기부터는 그날을 반차 없는 날로 본다.
    var leaveReqMin = leaveMin;
    var leaveCanceled = !!(workLeave && dateStr >= ASK_FROM && plan.work && leaveReqMin > 0 && leaveReqMin < plan.planMin);
    if (leaveCanceled) leaveMin = 0;

    var closed = dateStr < todayStr;
    var missingOut = !!open && closed;                            // 지난 날 열린 구간 = 퇴근 미체크
    var absent = plan.work && closed && !ins.length && !leaves.length;
    var deficitMin = 0, overtimeMin = 0, stayMin = 0;
    // 부족분 확정 시점: ①마감된 날 ②'오늘인데 퇴근을 찍어 열린 구간이 없을 때'(2026-07-24 유성 실기기 "일찍 퇴근했는데
    //   연차가 안 줄어든다" — 그날이 지나야 계산해서 화면에 아무 일도 안 일어났었음). 재출근하면 open이 생겨 다시 0 =
    //   파생 구조가 곧 복원(유성 "다시 출근하면 돌아와야 하는 것 아닌가" = 맞음).
    var settled = closed || (isToday && !open && segs.length > 0);
    if (plan.work && settled && !missingOut && !absent) {
      // 정의(2026-07-24 유성 확정): 하루 기준 = "몇 시에 왔는가"가 아니라 "소정 N시간을 채웠는가".
      //   늦게 왔으면 늦게까지 채우면 부족분 0 → 지각은 어떤 차감도 만들지 않는다(위 ⚖️ 불변과 일치).
      //   오차 허용 = graceMin(지각 판정과 같은 숫자, 규칙 하나). 허용치 이하=0, 초과면 전체(지각 판정과 동일한 임계 방식).
      var shortMin = Math.max(0, plan.planMin - workedMin - leaveMin);
      deficitMin = shortMin <= settings.graceMin ? 0 : shortMin;     // 소정 미달분(분) → 연차 차감 후보
    }
    // 반차 날 돌려받기(11-05 유성 「권장대로」, ASK_FROM부터) — 남은 소정(needMin = 소정 − 반차)을 넘겨 일한 분을 반차 시간까지 돌려준다.
    //   「더 일할게요」 기록(휴가근무, 또는 4시간 물음의 연장 — 소정을 넘겨 일했으면 반차 시간도 일한 것)이 있을 때만. 확정 시점 = 미달과 같다(settled).
    //   하루 연차(반차 = 소정 전부)는 돌려주지 않는다 — 위 머리 주석.
    var leaveBackMin = 0;
    var needMin = plan.work ? plan.planMin - leaveMin : 0;
    var isHalf = plan.work && leaveMin > 0 && leaveMin < plan.planMin;
    if (leaveCanceled) leaveBackMin = leaveReqMin;                   // 취소 = 누른 순간 전부(퇴근 전에도 — 남은 연차가 바로 돌아옴). 미달은 위에서 보통 날로 셈함
    else if (dateStr >= ASK_FROM && isHalf && settled && !missingOut && !absent && more)   // 옛 연장 기록만 있는 날 = 옛 돌려받기
      leaveBackMin = Math.min(leaveMin, Math.max(0, workedMin - needMin));
    // 미승인 연장만은 마감된 날에만 센다 — 당일 집계에 얹으면 '실시간 초과 신호'가 되어 불변(실시간 경고 0)에 닿는다.
    if (plan.work && closed && !missingOut && !absent) {
      var overMin = Math.max(0, workedMin - plan.planMin);
      if (dateStr >= ASK_FROM) {                                     // C안: 「더 일할게요」를 누른 날만 연장, 안 누른 날은 머문 시간(위 ASK_FROM)
        overtimeMin = more ? overMin : 0;                            // 누른 날 = 1분부터 다(11-05) · 소정을 채운 때부터 센다(누른 시각부터가 아니다 — 늦게 눌러도 손해 없음)
        // 머문 시간 = 남은 소정을 넘긴 분 중 반차로 돌려받지도, 연장도 아닌 분(반차 없는 날은 넘긴 분 그대로) — 10분부터(근무 아님)
        var uncounted = Math.max(0, workedMin - needMin) - (leaveCanceled ? 0 : leaveBackMin) - overtimeMin;   // 취소한 날 needMin = 소정(보통 날)
        stayMin = uncounted >= OT_MIN ? uncounted : 0;
      } else overtimeMin = dateStr >= OT_FROM
        ? (overMin >= OT_MIN ? overMin : 0)                          // 11월부터: 10분 이상이면 전부(위 OT_MIN)
        : (overMin <= settings.graceMin ? 0 : overMin);              // 그 전: 채우려다 몇 분 넘긴 건 연장 아님(같은 오차)
    }
    // 휴무일·공휴일 근무(2026-10-10 판정 A, 유성 「추가일 수도, 대신일 수도」) = 소정이 없는 날 일한 시간.
    //   19 @48부터 그날도 찍히는데 위 연장은 근무일만 세서 월마감 어디에도 안 나왔다 → **따로** 센다(어떻게 셈할지는 월마감에서 사람이 본다).
    //   ⚠️이 파일은 attend(공개 레포)에 그대로 복사된다 — 계약·임금 근거는 여기 쓰지 말고 비공개 Code.js `_closeMonth_` 주석에.
    //   근무분엔 원래대로 들어가고 연장·미달·지각과 섞지 않는다. 규칙은 미승인 연장과 같다 = 마감된 날만(실시간 신호 0)·퇴근 미체크 제외·같은 오차(graceMin 이하=0).
    //   바꾼 날인지(그 주에 쉰 근무일이 있나)는 monthView가 붙인다 — 확정은 관리자 「근무일 바꾸기」(파생이라 지난 날까지 다시 셈).
    var offdayMin = 0;
    if (!plan.work && plan.why !== '시작전' && closed && !missingOut) offdayMin = workedMin <= settings.graceMin ? 0 : workedMin;
    var dsOut = {
      date: dateStr, plan: plan, segments: segs, open: open, firstIn: firstIn,
      lastOut: outs.length ? outs[outs.length - 1] : null, workedMin: workedMin,
      late: late, lateMin: lateMin, leaves: leaves, leaveMin: leaveMin, leaveReqMin: leaveReqMin, leaveCanceled: leaveCanceled, amended: amended,   // leaveMin = 그날 인정되는 휴가 분(반차를 취소한 날 0 — 게이지, 물음, 미달 기준) / leaveReqMin = 신청한 분
      missingOut: missingOut, absent: absent, deficitMin: deficitMin, overtimeMin: overtimeMin, offdayMin: offdayMin,
      stayMin: stayMin, more: more,   // more = 그날 「더 일할게요」 {what, at} 또는 null(마감 전에도 실린다 — 위젯·앱이 물음을 거둘 때 씀)
      sickMark: sickMark, sickMarkMin: sickMark && !sickMark.pending ? deficitMin : 0,   // 병가 표시(12-20) — 그날 미달 중 「병가」 이름이 붙은 분(= 미달 전부, 돈은 미달과 같음)
      workLeave: workLeave, leaveBackMin: leaveBackMin,   // 반차 날 「더 일할게요」 {at}(마감 전에도 실림) · 돌려받은 반차 분(leaveMin은 신청한 그대로 — 게이지·물음 기준)
      closed: closed, external: false, externalPlace: '', remoteOut: remoteOut
    };
    var cap = shownCapOf(dsOut, dateStr);
    dsOut.shownMin = cap == null ? workedMin : Math.min(workedMin, cap);   // 화면 「근무」(12-25) — 계산(미달, 연장, 머문 시간)은 workedMin 그대로
    return dsOut;
  }
  // 화면에 보일 「근무」의 상한(12-25 유성 「권장대로」 — 넘긴 시간 = 머문 시간, 근무 아님을 화면에도). null = 상한 없음.
  //   ASK_FROM부터 근무일에 연장 기록이 없으면 소정에서 멈춘다. 반차 날(확정된 휴가만 — 대기 신청은 안 셈)에 「더 일할게요」(휴가근무) 없이 퇴근했으면
  //   「소정 − 반차」에서 멈춘다(엔진 머문 시간과 같은 셈). 근무 중이거나 휴가근무를 눌렀으면 소정. 하루 연차 날 출근은 소정(0으로 보이지 않게).
  //   서버(관리자 표, 월마감 문자), 앱(오늘 화면, 달력), 알약(퇴근 뒤 글)이 이 값 하나를 쓴다.
  function shownCapOf(st, dateStr) {
    var p = st.plan;
    if (!p || !p.work || st.more || st.external || dateStr < ASK_FROM) return null;
    var ok = 0;
    (st.leaves || []).forEach(function (l) { if (!l.pending) ok += (l.hours || 0) * 60; });
    ok = Math.min(ok, p.planMin);
    if (ok > 0 && ok < p.planMin && !st.workLeave && !st.open && (st.segments || []).length) return p.planMin - ok;
    return p.planMin;
  }
  // 오늘 「퇴근하기 / 더 일할게요」를 물을 날인가(C안 — 시간 조건 「소정을 채웠나」는 부르는 쪽이 지금 시각으로 본다)
  function askOn(dateStr) { return dateStr >= ASK_FROM; }

  // ── 미기록일(케이스 A=퇴근만 없음 / B=둘 다 없음) — 닫기 불가 시트 소스, 오래된 날부터 ──
  //    판정 시작 = max(발생 시작월 1일, 첫 도장 날짜): 도입 전 기간(시드 부여만 있던 7월, 런치 지연분)을
  //    미기록으로 몰아 첫 화면을 시트 큐로 막던 런치 블로커 수정(2026-07-22). 도장 0이면 판정 자체를 안 시작.
  function missingDays(events, settings, todayStr) {
    var corr = corrections(events);
    var swaps = swapOverrides(events, settings);
    var firstPunch = null;
    for (var fp = 0; fp < events.length; fp++) {
      var t6 = events[fp].type;
      if (t6 === '출근' || t6 === '퇴근' || t6 === '보정퇴근') { firstPunch = events[fp].date; break; }
    }
    if (!firstPunch) return [];
    var from = settings.accrualFrom + '-01';
    if (firstPunch > from) from = firstPunch;
    if (settings.startFrom && settings.startFrom > from) from = settings.startFrom; // 시작 전 열린 출근(missingOut은 plan 무관)도 차단
    var out = [];
    for (var d = from; d < todayStr; d = addDays(d, 1)) {
      var st = dayStatus(d, events, settings, swaps, corr, todayStr, null);
      if (st.external) continue;
      if (st.missingOut) out.push({ date: d, kind: 'out', end: st.plan.end || null, firstIn: st.firstIn });
      else if (st.absent) out.push({ date: d, kind: 'both' });
    }
    return out;
  }

  // ── 월 개근 판정: 그 달 모든 소정근로일에 결근이 없다 ──
  //    지각·소정 미달=개근 유지(법무 811-4808 결) / 연차·병가(차감)=출근 간주 / 미체크(보정 없음)=출근은 했으므로 개근 유지
  //    ⚠️ 무급 병가(잔여 0 상태의 병가)도 "절차 밟은 병가"라 v1은 개근 유지로 본다 —
  //       행정해석 원문 확인(빌드 체크) 후 달라지면 이 함수만 고침.
  function perfectMonth(ym, events, settings, swaps, corr, todayStr) {
    var days = monthDates(ym);
    for (var i = 0; i < days.length; i++) {
      var st = dayStatus(days[i], events, settings, swaps, corr, todayStr, null);
      if (st.absent) return false;
    }
    return true;
  }

  // 그 달에 소정근로일이 하나라도 있는가 — 근무일 0인 달(startFrom을 달 뒤로 미룸·전부 휴무)은
  //   '개근'의 대상이 아니다. 가드 없으면 perfectMonth가 공허하게 참이 되어 일하지 않은 달에도
  //   240분이 발생했다(유령 발생 — 2026-07-25 sweep. 예: 런치가 밀려 startFrom을 9/1로 옮긴 경우의 8월).
  function monthHasWorkday(ym, settings, swaps) {
    var days = monthDates(ym);
    for (var i = 0; i < days.length; i++) if (dayPlan(days[i], settings, swaps).work) return true;
    return false;
  }

  // ── 연차 원장: 발생 lot(월할) + 보너스 lot → 차감 시뮬레이션 ──
  //    발생: accrualFrom부터, 달이 다 지나고 개근이면 다음달 1일에 240분 발생, 발생일+12개월 만료.
  //    차감 순서: 보너스 먼저 → 만료 임박 lot 먼저.
  function buildLots(events, settings, swaps, corr, todayStr) {
    var lots = [];
    var ym = settings.accrualFrom;
    while (firstOfNextMonth(ym) <= todayStr) { // 달이 다 지나야 발생 (8월분=9/1)
      if (monthHasWorkday(ym, settings, swaps) && perfectMonth(ym, events, settings, swaps, corr, todayStr)) {
        var grantAt = firstOfNextMonth(ym);
        lots.push({ kind: '월차', label: ym + ' 개근', at: grantAt, min: MONTH_GRANT_MIN, expires: addMonths(grantAt, LOT_LIFE_MONTHS) });
      }
      ym = firstOfNextMonth(ym).slice(0, 7);
    }
    for (var i = 0; i < events.length; i++) {
      var e = events[i];
      if (e.type === '부여' && e.val) {
        lots.push({ kind: '보너스', label: e.val.note || '관리자 부여', at: e.date, min: e.val.hours * 60, expires: addMonths(e.date, LOT_LIFE_MONTHS) });
      }
    }
    lots.sort(function (a, b) { return a.at < b.at ? -1 : a.at > b.at ? 1 : 0; });
    return lots;
  }

  // 차감 목록(시간순): 신청형(연차·병가=이벤트 날짜) + 확정된 날의 소정 미달분
  //   ⚠️ label에 날짜를 넣지 않는다 — 표시하는 쪽(연차 내역)이 `row.at + ': '`를 앞에 붙이므로
  //      날짜를 label에도 넣으면 "2026-08-03: 2026-08-03 연차 4시간"으로 두 번 찍힌다(2026-07-24 수정).
  function buildDeductions(events, settings, swaps, corr, todayStr) {
    var ded = [];
    var seen = {};
    var reqIdx = requestIndex(events);
    for (var i = 0; i < events.length; i++) {
      var e = events[i];
      if ((e.type === '연차' || e.type === '병가') && e.val) {
        ded.push({ at: e.date, min: e.val.hours * 60, type: e.type, label: e.type + ' ' + e.val.hours + '시간', leave: true });
      }
      // 신청=즉시 차감(§10.3) — 반려·취소면 목록에서 빠져 파생 재계산이 곧 lot 복원
      if (e.type === '신청' && e.val && e.val.rid && reqIdx[e.val.rid] && reqActive(reqIdx[e.val.rid]) && !reqMark(e.val)) {   // 병가 표시는 차감 줄을 안 만든다(아래 미달 줄의 이름만 바꿈)
        var kd = reqKind(e.val);
        ded.push({ at: e.date, min: e.val.hours * 60, type: kd, label: kd + ' ' + e.val.hours + '시간', leave: true });
      }
    }
    // 확정된 소정근로일의 미달분 — 이벤트가 있는 날만 훑으면 결근일을 놓치므로 계획일 전체 훑기
    //   (결근=absent은 차감이 아니라 무급 — 미달분 차감은 "출근은 했는데 소정을 못 채운" 경우만)
    //   오늘까지 훑는다: dayStatus가 '오늘이지만 퇴근을 찍은' 날을 확정으로 보므로(당일 반영, 재출근=복원).
    var scanFrom = settings.accrualFrom + '-01';
    if (events.length) { var d0 = events[0].date; if (d0 < scanFrom) scanFrom = d0; }
    if (settings.startFrom && settings.startFrom > scanFrom) scanFrom = settings.startFrom; // 시작 전 테스트 도장의 미달분 차감 오염 차단
    for (var d = scanFrom; d <= todayStr; d = addDays(d, 1)) {
      if (seen[d]) continue; seen[d] = 1;
      var st = dayStatus(d, events, settings, swaps, corr, todayStr, null);
      if (st.deficitMin > 0) ded.push(st.sickMark && !st.sickMark.pending   // 확인 전(지난날 대기)은 이름을 안 바꾼다 — 반려되면 표기가 어긋남(리뷰). 병가 표시한 날 = 같은 분, 이름만 「병가」(「조퇴」 낱말은 07월에 피한 결정 — 시험 ⓙ)
        ? { at: d, min: st.deficitMin, type: '병가', label: '병가 ' + fmtMin(st.deficitMin), mark: true }
        : { at: d, min: st.deficitMin, type: '소정 미달', label: '소정 미달 ' + fmtMin(st.deficitMin) });
      // 반차 날 돌려받기(11-05) — 그날 휴가 차감을 돌려받은 분만큼 줄인다(값을 지우지 않고 그 줄의 분을 줄임, 라벨에 남김)
      var back = st.leaveBackMin || 0;
      for (var b = 0; b < ded.length && back > 0; b++) {
        if (!ded[b].leave || ded[b].at !== d) continue;
        var give = Math.min(ded[b].min, back);
        ded[b].min -= give; back -= give;
        ded[b].label += st.leaveCanceled ? ' (반차 취소)' : ' (' + fmtMin(give) + ' 일해서 돌려받음)';
      }
    }
    ded.sort(function (a, b) { return a.at < b.at ? -1 : a.at > b.at ? 1 : 0; });
    return ded;
  }

  // lot 시뮬레이션. 반환: 잔여(base/bonus)·무급분·원장 행들
  function applyLedger(lots, deductions, todayStr) {
    var work = lots.map(function (l) { return { kind: l.kind, label: l.label, at: l.at, min: l.min, left: l.min, expires: l.expires }; });
    var rows = [], unpaidMin = 0;
    work.forEach(function (l) { rows.push({ at: l.at, kind: l.kind === '보너스' ? '부여' : '발생', label: l.label, deltaMin: +l.min }); });
    for (var i = 0; i < deductions.length; i++) {
      var d = deductions[i], need = d.min;
      var avail = work.filter(function (l) { return l.at <= d.at && l.expires > d.at && l.left > 0; });
      avail.sort(function (a, b) { // 보너스 먼저 → 만료 임박 먼저
        if (a.kind !== b.kind) return a.kind === '보너스' ? -1 : 1;
        return a.expires < b.expires ? -1 : 1;
      });
      var took = 0;
      for (var j = 0; j < avail.length && need > 0; j++) {
        var take = Math.min(avail[j].left, need);
        avail[j].left -= take; need -= take; took += take;
      }
      if (took > 0) rows.push({ at: d.at, kind: '차감', label: d.label, deltaMin: -took });
      if (need > 0) { unpaidMin += need; rows.push({ at: d.at, kind: '무급', label: d.label + ' (연차 부족분)', deltaMin: 0, unpaidMin: need }); }
    }
    var baseLeft = 0, bonusLeft = 0, expiredMin = 0, liveLots = [];
    work.forEach(function (l) {
      var live = l.expires > todayStr;
      if (!live && l.left > 0) { expiredMin += l.left; rows.push({ at: l.expires, kind: '소멸', label: l.label, deltaMin: -l.left }); return; }
      if (l.left > 0) liveLots.push({ kind: l.kind, label: l.label, at: l.at, leftMin: l.left, expires: l.expires });
      if (l.kind === '보너스') bonusLeft += l.left; else baseLeft += l.left;
    });
    rows.sort(function (a, b) { return a.at < b.at ? -1 : a.at > b.at ? 1 : 0; });
    return { baseMin: baseLeft, bonusMin: bonusLeft, unpaidMin: unpaidMin, expiredMin: expiredMin, rows: rows, liveLots: liveLots };
  }

  // 종합 잔액
  function balance(events, settings, todayStr) {
    var corr = corrections(events);
    var swaps = swapOverrides(events, settings);
    var lots = buildLots(events, settings, swaps, corr, todayStr);
    var ded = buildDeductions(events, settings, swaps, corr, todayStr);
    return applyLedger(lots, ded, todayStr);
  }

  // 신청 검증+미리보기: 연차=잔여 한도 하드 차단 / 병가=잔여 초과분 무급 안내
  function previewRequest(events, settings, todayStr, kind, dateStr, hours) {
    var before = balance(events, settings, todayStr);
    var plan = dayPlan(dateStr, settings, swapOverrides(events, settings));
    if (!plan.work) return { ok: false, code: 'notwork', reason: '근무일이 아니에요', baseMin: before.baseMin, bonusMin: before.bonusMin };
    var after = balance(events.concat([{ at: '', emp: settings.emp, date: dateStr, type: kind, val: { hours: hours } }]), settings, todayStr);
    var unpaidAdd = Math.max(0, after.unpaidMin - before.unpaidMin);
    if (kind === '연차' && unpaidAdd > 0) { // 미발생 선사용 하드 차단(§60⑤) — 그 날짜 기준 쓸 수 있는 lot으로 판정
      // code='short' — 화면이 "그럼 뭘 할 수 있나"(병가 길)를 붙이는 근거. 문자열 매칭 금지(문구는 바뀐다).
      return { ok: false, code: 'short', reason: '남은 연차가 부족해요 (' + fmtMin(before.baseMin + before.bonusMin) + ')', baseMin: before.baseMin, bonusMin: before.bonusMin };
    }
    return {
      ok: true, baseMin: before.baseMin, bonusMin: before.bonusMin,
      afterBaseMin: after.baseMin, afterBonusMin: after.bonusMin,
      unpaidAddMin: unpaidAdd
    };
  }

  // 월 요약(캘린더·프로그레스·나의 근태 공용)
  function monthView(ym, events, settings, todayStr, nowHms) {
    var corr = corrections(events);
    var swaps = swapOverrides(events, settings);
    var reqIdx = requestIndex(events);
    var days = monthDates(ym), out = [], planTotal = 0, workedTotal = 0, shownTotal = 0;
    var lateCount = 0, absentCount = 0, leaveCount = 0, leaveMinTotal = 0, overtimeTotal = 0, deficitTotal = 0;
    var amendCount = 0, missingOutCount = 0, remoteOutCount = 0, offdayTotal = 0, offdays = [];
    var stayTotal = 0, stays = [], moreTotal = 0, mores = [], backTotal = 0, backs = [], markTotal = 0;   // backs = 반차 날 일해서 돌려받은 날들(월마감 문자 「반차 근무」 줄, 11-05)   // C안(ASK_FROM부터): 머문 시간 날들·「더 일할게요」 연장 날들(월마감 문자 줄의 소스)
    for (var i = 0; i < days.length; i++) {
      var st = dayStatus(days[i], events, settings, swaps, corr, todayStr, days[i] === todayStr ? nowHms : null);
      if (st.plan.work) planTotal += st.plan.planMin;
      workedTotal += st.workedMin;
      // 화면에 보일 「근무」(12-25 유성 「권장대로」 — 달력 상세, 월 합계도 멈춘 값, 규칙 = shownCapOf).
      //   계산(미달, 연장, 머문 시간)과 월마감 시트 칸은 workedMin 그대로 두고 화면용 값만 따로 싣는다.
      var shown = st.shownMin;
      shownTotal += shown;
      if (st.late) lateCount++;
      if (st.absent) absentCount++;
      var usedLeave = (st.leaveReqMin != null ? st.leaveReqMin : st.leaveMin) - (st.leaveBackMin || 0);   // 쓴 휴가 = 신청 − 반차 날 일해서 돌려받은 분(11-05) — 다 돌려받은 날은 휴가 날로 안 센다
      if (st.leaves.length && usedLeave > 0) { leaveCount++; leaveMinTotal += usedLeave; }
      if (st.leaveBackMin) { backTotal += st.leaveBackMin; backs.push({ date: days[i], min: st.leaveBackMin, canceled: !!st.leaveCanceled }); }   // canceled = 반차 취소(12-25) — 월마감 문자 「반차 취소」 줄
      if (st.amended) amendCount++;
      if (st.missingOut) missingOutCount++;
      if (st.remoteOut) remoteOutCount++;
      overtimeTotal += st.overtimeMin; deficitTotal += st.deficitMin; markTotal += st.sickMarkMin || 0;
      if (st.offdayMin) { offdayTotal += st.offdayMin; offdays.push({ date: days[i], min: st.offdayMin, maybeSwap: false }); }
      if (st.stayMin) { stayTotal += st.stayMin; stays.push({ date: days[i], min: st.stayMin, half: st.leaveMin > 0 && st.leaveMin < st.plan.planMin }); }   // half = 반차 날(취소한 날은 leaveMin 0 = 보통 날)(머문 시간에 반차 시간이 들어 있음 — 문자에 표시)
      if (st.more && st.overtimeMin && days[i] >= ASK_FROM) { moreTotal += st.overtimeMin; mores.push({ date: days[i], min: st.overtimeMin, what: st.more.what }); }
      // 그 날짜 신청들(상태 포함 — 캘린더 대기 점·확정 텍스트·처리 내역의 소스)
      var reqs = [];
      Object.keys(reqIdx).forEach(function (rid) {
        var r = reqIdx[rid];
        if (r.ev.date !== days[i]) return;
        reqs.push({
          rid: rid, hours: r.ev.val.hours, half: reqHalf(r.ev.val),
          kind: reqKind(r.ev.val), mark: reqMark(r.ev.val),
          status: reqStatus(r, settings, swaps, todayStr, nowHms)
        });
      });
      // 캘린더 점: ok(정상)·la(지각)·lv(휴가병가)·mx(미체크 링)·pd(대기) — 근무+휴가면 2개
      var dots = [];
      if (st.segments.length || st.open || st.external) dots.push(st.missingOut ? 'mx' : (st.late ? 'la' : 'ok'));   // 외부근무(12-26) = 도장 없이 소정 인정 → 정상 점(옛 판은 점이 없어 결근한 날과 같아 보였다)
      if (!st.leaveCanceled && st.leaves.some(function (l) { return !l.pending; })) dots.push('lv');   // 반차를 취소한 날(12-25)은 휴가 점 없음
      if (st.leaves.some(function (l) { return l.pending; })) dots.push('pd');
      if (st.sickMark && dots.indexOf(st.sickMark.pending ? 'pd' : 'lv') < 0) dots.push(st.sickMark.pending ? 'pd' : 'lv');   // 병가 표시 날 = 휴가 점(대기면 대기 점)
      out.push({
        date: days[i], work: st.plan.work, hol: st.plan.why === '공휴일',
        holBadge: st.plan.why === '공휴일' && !!schedFor(settings, days[i])[String(weekday(days[i]))], // 원래 근무 요일의 공휴일만 '휴무' 배지
        dots: dots, requests: reqs, external: st.external, externalPlace: st.externalPlace,
        segs: st.segments, open: st.open, leaves: st.leaves, late: st.late, amended: st.amended,
        missingOut: st.missingOut, absent: st.absent, workedMin: st.workedMin, shownMin: shown, remoteOut: st.remoteOut,
        planStart: st.plan.start || null, planEnd: st.plan.end || null, offdayMin: st.offdayMin,
        stayMin: st.stayMin, more: st.more, overtimeMin: st.overtimeMin,
        workLeave: st.workLeave, leaveCanceled: !!st.leaveCanceled, leaveBackMin: st.leaveBackMin, sickMark: st.sickMark, sickMarkMin: st.sickMarkMin, deficitMin: st.deficitMin
      });
    }
    // 「바꾼 날일 수 있어요」 = 그 주(월~일)에 쉰 근무일(absent)이 있다 → 근무일 바꾸기로 정리할 후보(판단은 유성).
    //   없으면 추가 근무로 본다. 주가 달을 넘어가도 그 날짜로 직접 판정한다.
    offdays.forEach(function (o) {
      var ws = addDays(o.date, -((weekday(o.date) + 6) % 7));
      for (var k = 0; k < 7; k++) {
        var dd = addDays(ws, k);
        if (dd >= todayStr) break;
        if (dayStatus(dd, events, settings, swaps, corr, todayStr, null).absent) { o.maybeSwap = true; break; }
      }
    });
    return {
      ym: ym, days: out, planMin: planTotal, workedMin: workedTotal, shownMin: shownTotal,   // shownMin = 화면 「근무」(위 12-25)
      lateCount: lateCount, absentCount: absentCount, leaveCount: leaveCount, leaveMin: leaveMinTotal,
      overtimeMin: overtimeTotal, deficitMin: deficitTotal, sickMarkMin: markTotal, offdayMin: offdayTotal, offdays: offdays,
      // overtimeMin = 그 달 연장 합(ASK_FROM 전 날 = 미승인 연장 플래그, 그 뒤 = 「더 일할게요」 연장) · moreMin = 그중 「더 일할게요」분
      moreMin: moreTotal, mores: mores, stayMin: stayTotal, stays: stays, leaveBackMin: backTotal, leaveBacks: backs,
      amendCount: amendCount, missingOutCount: missingOutCount, remoteOutCount: remoteOutCount,
      perfect: perfectMonth(ym, events, settings, swaps, corr, todayStr)
    };
  }

  return {
    ymd: ymd, addDays: addDays, toMin: toMin, fmtMin: fmtMin, fmtHm: fmtHm, monthDates: monthDates,
    firstOfNextMonth: firstOfNextMonth, addMonths: addMonths,
    corrections: corrections, swapOverrides: swapOverrides, schedFor: schedFor, dayPlan: dayPlan, dayStatus: dayStatus,
    perfectMonth: perfectMonth, monthHasWorkday: monthHasWorkday, buildLots: buildLots, buildDeductions: buildDeductions,
    applyLedger: applyLedger, balance: balance, previewRequest: previewRequest, monthView: monthView,
    requestIndex: requestIndex, reqActive: reqActive, reqStatus: reqStatus, reqHalf: reqHalf,
    leaveStartMin: leaveStartMin, listRequests: listRequests, reqSick: reqSick, reqMark: reqMark, reqKind: reqKind, missingDays: missingDays,
    askOn: askOn, shownCapOf: shownCapOf, ASK_FROM: ASK_FROM, MORE_WHAT: MORE_WHAT, OT_MIN: OT_MIN
  };
})();
if (typeof module !== 'undefined' && module.exports) module.exports = AttEngine; // node 테스트용 (GAS에선 무시)
