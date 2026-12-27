import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { day, methodName, post, rupees } from '../api.js'
import { useAction, useLoad } from '../shop.jsx'
import { Badge, ErrorBox, Field, Loading, formValues } from '../ui.jsx'

export function OrdersPage() {
  const { data, error } = useLoad('/orders')
  if (error) return <ErrorBox text={error} />
  if (!data) return <Loading />
  return (
    <>
      <h1 className="h3 mb-4">My orders</h1>
      {data.length === 0 && <p>You have no orders yet. <Link to="/">See products</Link></p>}
      {data.map(o => (
        <Link className="d-flex flex-wrap gap-3 align-items-center border-bottom py-3 text-decoration-none" to={o.status === 'Placed' ? `/pay/${o.salesOrderId}` : `/orders/${o.salesOrderId}`} key={o.salesOrderId}>
          <strong>{o.orderNumber}</strong>
          <span className="me-auto">{day(o.orderDate)}</span>
          <span>{rupees(o.totalAmount)}</span>
          <Badge text={o.status === 'Placed' ? 'Waiting for payment' : o.status} />
        </Link>
      ))}
    </>
  )
}

/** Shows one order. Customers and staff both use it. */
export function OrderView({ data, onReturn }) {
  const { order, invoice, delivery, items, payments, returns } = data
  return (
    <>
      <div className="table-responsive mb-4">
        <table className="table align-middle">
          <thead><tr><th>Product</th><th className="money">Qty</th><th className="money">Price</th><th className="money">GST</th><th className="money">Total</th>{onReturn && <th className="no-print" />}</tr></thead>
          <tbody>
            {items.map(i => (
              <tr key={i.salesOrderItemId}>
                <td>{i.productName}</td><td className="money">{i.quantity}</td><td className="money">{rupees(i.unitPrice)}</td>
                <td className="money">{i.gstPercent}%</td><td className="money">{rupees(i.lineTotal)}</td>
                {onReturn && <td className="no-print">{order.status === 'Delivered' && i.returnedQuantity < i.quantity &&
                  <button className="btn btn-sm btn-outline theme-secondary" onClick={() => onReturn(i)}>Return</button>}</td>}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="row g-6">
        <div className="col-12 md:col-6">
          <h2 className="h5">Invoice {invoice.invoiceNumber}</h2>
          <p className="fg-3 small">{day(invoice.invoiceDate)}, place of supply: {invoice.placeOfSupply}</p>
          {[['Price', invoice.taxableAmount], ['CGST', invoice.cgstAmount], ['SGST', invoice.sgstAmount], ['IGST', invoice.igstAmount]]
            .filter(([name, amount]) => amount > 0 || name === 'Price')
            .map(([name, amount]) => <div className="d-flex justify-content-between" key={name}><span>{name}</span><span>{rupees(amount)}</span></div>)}
          <div className="d-flex justify-content-between fw-bold border-top pt-2 mt-2"><span>Total</span><span>{rupees(invoice.totalAmount)}</span></div>
        </div>
        <div className="col-12 md:col-6">
          <h2 className="h5">Delivery <Badge text={delivery.status} /></h2>
          <p>{delivery.shipToName}<br />{delivery.shipToAddress}<br />{delivery.shipToCity}, {delivery.shipToState} {delivery.shipToPinCode}</p>
          {delivery.trackingNumber && <p>Tracking: {delivery.courierName} {delivery.trackingNumber}</p>}
          {delivery.deliveredDate && <p>Delivered on {day(delivery.deliveredDate)}</p>}
        </div>
        <div className="col-12">
          <h2 className="h5">Payments</h2>
          {payments.length === 0 && <p>No payment yet.</p>}
          {payments.map(p => (
            <div className="d-flex flex-wrap gap-3 border-bottom py-2" key={p.paymentNumber}>
              <span className="me-auto">{methodName(p.paymentMethod)}{p.receiptNumber && <span className="fg-3 small"> Receipt {p.receiptNumber}</span>}</span>
              <span>{rupees(p.amount)}</span><Badge text={p.status} />
            </div>
          ))}
        </div>
        {returns.length > 0 && (
          <div className="col-12">
            <h2 className="h5">Returns</h2>
            {returns.map(r => (
              <div className="d-flex flex-wrap gap-3 border-bottom py-2" key={r.returnId}>
                <span className="me-auto">{r.quantity} x {r.productName}: {r.reason}</span><span>{rupees(r.refundAmount)}</span><Badge text={r.status} />
              </div>
            ))}
          </div>
        )}
      </div>
    </>
  )
}

export function OrderPage() {
  const { id } = useParams()
  const { data, error: loadError, reload } = useLoad('/orders/' + id)
  const [item, setItem] = useState(null)
  const { busy, error, run } = useAction()
  if (loadError) return <ErrorBox text={loadError} />
  if (!data) return <Loading />

  const { order } = data
  const canCancel = order.invoiceStatus === 'Unpaid' && ['Placed', 'Confirmed'].includes(order.status)
  const sendReturn = e => {
    e.preventDefault()
    const v = formValues(e.currentTarget)
    run(async () => {
      await post('/orders/returns', { salesOrderItemId: item.salesOrderItemId, quantity: Number(v.quantity), reason: v.reason })
      setItem(null)
      await reload()
    })
  }

  return (
    <>
      <div className="d-flex flex-wrap gap-3 align-items-center mb-4">
        <h1 className="h3 mb-0">{order.orderNumber}</h1><Badge text={order.status} />
        <span className="ms-auto d-flex gap-2 no-print">
          {order.status === 'Placed' && <Link className="btn btn-solid theme-primary" to={'/pay/' + id}>Pay now</Link>}
          {canCancel && <button className="btn btn-outline theme-danger" disabled={busy}
            onClick={() => window.confirm('Cancel this order?') && run(async () => { await post(`/orders/${id}/cancel`); await reload() })}>Cancel order</button>}
          <button className="btn btn-outline theme-secondary" onClick={() => window.print()}>Print</button>
        </span>
      </div>
      <ErrorBox text={error} />
      {item && (
        <form className="card mb-4" onSubmit={sendReturn}><div className="card-body"><div className="row g-3">
          <h2 className="h5 col-12">Return {item.productName}</h2>
          <Field label="How many?" name="quantity" type="number" min="1" max={item.quantity - item.returnedQuantity} defaultValue="1" required className="col-12 md:col-3" />
          <Field label="Reason" name="reason" required maxLength="250" className="col-12 md:col-9" />
          <div className="col-12 d-flex gap-2">
            <button className="btn btn-solid theme-primary" disabled={busy}>Send request</button>
            <button type="button" className="btn btn-outline theme-secondary" onClick={() => setItem(null)}>Close</button>
          </div>
        </div></div></form>
      )}
      <OrderView data={data} onReturn={setItem} />
    </>
  )
}
