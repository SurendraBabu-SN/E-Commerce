import { useState } from 'react'
import { Navigate, useNavigate, useParams } from 'react-router-dom'
import { methodName, methods, post, rupees } from '../api.js'
import { useAction, useLoad } from '../shop.jsx'
import { ErrorBox, Loading } from '../ui.jsx'

const loadRazorpay = () => new Promise((resolve, reject) => {
  if (window.Razorpay) return resolve()
  const script = document.createElement('script')
  script.src = 'https://checkout.razorpay.com/v1/checkout.js'
  script.onload = resolve
  script.onerror = () => { script.remove(); reject(new Error('Could not open the payment page. Check your internet.')) }
  document.body.append(script)
})

// Card and UPI details are typed on Razorpay's page. Our website never sees them.
const openRazorpay = async (payment, method) => {
  await loadRazorpay()
  return new Promise((resolve, reject) => {
    const page = new window.Razorpay({
      key: payment.publicKey,
      order_id: payment.gatewayOrderRef,
      amount: Math.round(payment.amount * 100),
      currency: 'INR',
      name: 'My Shop',
      description: payment.orderNumber,
      prefill: { method: { UPI: 'upi', NetBanking: 'netbanking' }[method] ?? 'card' },
      handler: r => resolve({ gatewayPaymentRef: r.razorpay_payment_id, signature: r.razorpay_signature }),
      modal: { ondismiss: () => reject(new Error('You closed the payment page. If money left your account, check My orders in a few minutes before you pay again.')) }
    })
    page.open()
  })
}

export default function Pay() {
  const { id } = useParams()
  const navigate = useNavigate()
  const { data, error: loadError } = useLoad('/orders/' + id)
  const [method, setMethod] = useState('UPI')
  const [test, setTest] = useState(null)     // the test payment page, used only in development
  const { busy, error, run } = useAction()

  if (loadError) return <ErrorBox text={loadError} />
  if (!data) return <Loading />
  if (data.order.status !== 'Placed') return <Navigate to={'/orders/' + id} replace />

  const confirm = async (payment, proof) => {
    const result = await post(`/payments/${payment.paymentId}/confirm`, proof)
    if (result.status === 'Failed') throw new Error(result.message + ' Please try again or choose another option.')
    navigate('/orders/' + id, { replace: true })
  }

  const pay = () => run(async () => {
    const payment = await post('/payments/start', { orderId: Number(id), method })
    if (payment.provider === 'Cash') navigate('/orders/' + id, { replace: true })
    else if (payment.provider === 'Simulator') setTest(payment)
    else await confirm(payment, await openRazorpay(payment, method))
  })

  if (test) {
    const finish = testOutcome => run(() => confirm(test, { testOutcome })).then(() => setTest(null))
    return (
      <div className="narrow card"><div className="card-body text-center py-5">
        <p><span className="badge badge-subtle theme-warning">Test payment, no real money</span></p>
        <h1 className="h4">{methodName(method)}</h1>
        <p className="fs-2xl fw-bold">{rupees(test.amount)}</p>
        <div className="d-flex justify-content-center gap-3">
          <button className="btn btn-solid theme-success" disabled={busy} onClick={() => finish('success')}>Payment works</button>
          <button className="btn btn-outline theme-danger" disabled={busy} onClick={() => finish('fail')}>Payment fails</button>
        </div>
      </div></div>
    )
  }

  return (
    <div className="narrow">
      <h1 className="h3">How do you want to pay?</h1>
      <p>{data.order.orderNumber}: <strong>{rupees(data.order.totalAmount)}</strong> including GST</p>
      <ErrorBox text={error} />
      <div className="d-grid gap-2 mb-4">
        {methods.map(m => (
          <label className="pay-option" key={m.id}>
            <input type="radio" name="method" checked={method === m.id} onChange={() => setMethod(m.id)} />
            <i className={'bi ' + m.icon} />
            <span><strong>{m.name}</strong><br /><span className="fg-3 small">{m.note}</span></span>
          </label>
        ))}
      </div>
      <button className="btn btn-lg btn-solid theme-primary w-100" disabled={busy} onClick={pay}>
        {busy ? 'Please wait...' : method === 'Cash' ? 'Confirm order' : `Pay ${rupees(data.order.totalAmount)}`}
      </button>
    </div>
  )
}
