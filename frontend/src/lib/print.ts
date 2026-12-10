import { formatDateTime, formatTaka } from './format'
import type { Payment, StudentDetail } from './types'

const esc = (s: string) => s.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!)

/** Prints a receipt from a hidden iframe, so nothing else on the page is printed and pop-up blockers are not involved. */
export function printReceipt(payment: Payment, student: Pick<StudentDetail, 'name' | 'mobile' | 'programName'>, dueAfter?: number): void {
  const iframe = document.createElement('iframe')
  iframe.setAttribute('aria-hidden', 'true')
  Object.assign(iframe.style, { position: 'fixed', right: '0', bottom: '0', width: '0', height: '0', border: '0' })
  document.body.appendChild(iframe)
  const doc = iframe.contentWindow!.document
  doc.open()
  doc.write(`<!doctype html><html lang="en"><head><meta charset="utf-8"><title>Receipt ${esc(payment.receiptNumber)}</title>
<style>
  body{font-family:system-ui,'Segoe UI','Noto Sans Bengali',sans-serif;color:#171a2e;margin:0;padding:28px;max-width:420px}
  h1{font-size:18px;margin:0 0 2px} .sub{color:#6b7090;font-size:12px;margin-bottom:18px}
  .no{font-size:26px;font-weight:700;letter-spacing:.08em;margin:6px 0 16px}
  table{width:100%;border-collapse:collapse;font-size:14px} td{padding:7px 0;border-bottom:1px dashed #cfd4e6} td:last-child{text-align:right;font-weight:600}
  .amount td{font-size:18px;border-bottom:2px solid #171a2e} .foot{margin-top:18px;color:#6b7090;font-size:11.5px}
</style></head><body>
<h1>Payment Receipt</h1><div class="sub">${esc(payment.branchName)} branch</div>
<div class="no">${esc(payment.receiptNumber)}</div>
<table>
<tr><td>Student</td><td>${esc(student.name)}</td></tr>
<tr><td>Mobile</td><td>${esc(student.mobile)}</td></tr>
<tr><td>Program</td><td>${esc(student.programName)}</td></tr>
<tr><td>Received at (Bangladesh time)</td><td>${esc(formatDateTime(payment.receivedAt))}</td></tr>
<tr class="amount"><td>Amount received</td><td>${esc(formatTaka(payment.amount))}</td></tr>
${dueAfter !== undefined ? `<tr><td>Remaining due</td><td>${esc(formatTaka(dueAfter))}</td></tr>` : ''}
</table>
<div class="foot">This receipt is valid only if the number above appears in the branch ledger. A reversed payment's receipt is void.</div>
</body></html>`)
  doc.close()
  iframe.onload = () => {
    iframe.contentWindow!.focus()
    iframe.contentWindow!.print()
    setTimeout(() => iframe.remove(), 1500)
  }
  // Some browsers fire load synchronously for document.write content.
  if (doc.readyState === 'complete') iframe.onload(new Event('load'))
}
