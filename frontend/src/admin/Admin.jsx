import { useState } from 'react'
import { NavLink, Route, Routes, useParams } from 'react-router-dom'
import { day, post, rupees } from '../api.js'
import { useAction, useLoad } from '../shop.jsx'
import { Badge, ErrorBox, Field, Loading, formValues } from '../ui.jsx'
import { OrderView } from '../pages/Orders.jsx'

const pages = [['', 'Dashboard'], ['orders', 'Sales orders'], ['returns', 'Returns'], ['products', 'Products'], ['purchases', 'Purchase orders']]
const lists = ['suppliers', 'customers', 'invoices', 'payments', 'receipts', 'deliveries', 'transactions', 'users', 'roles']

export default function Admin() {
  return (
    <div className="row g-6">
      <nav className="col-12 lg:col-2 no-print" aria-label="Admin"><div className="admin-menu">
        {pages.map(([path, name]) => <NavLink key={path} end={path === ""} to={'/admin/' + path}>{name}</NavLink>)}
        {lists.map(t => <NavLink key={t} className={({ isActive }) => isActive ? "text-capitalize active" : "text-capitalize"} to={'/admin/list/' + t}>{t}</NavLink>)}
      </div></nav>
      <div className="col-12 lg:col-10">
        <Routes>
          <Route index element={<Dashboard />} />
          <Route path="orders" element={<Orders />} />
          <Route path="orders/:id" element={<Order />} />
          <Route path="returns" element={<Returns />} />
          <Route path="products" element={<Products />} />
          <Route path="purchases" element={<Purchases />} />
          <Route path="list/:table" element={<Records />} />
        </Routes>
      </div>
    </div>
  )
}

function Table({ heads, children }) {
  return (
    <div className="table-responsive">
      <table className="table align-middle"><thead><tr>{heads.map((h, i) => <th key={i}>{h}</th>)}</tr></thead><tbody>{children}</tbody></table>
    </div>
  )
}

function Dashboard() {
  const { data, error } = useLoad('/admin/dashboard')
  if (error) return <ErrorBox text={error} />
  if (!data) return <Loading />
  const boxes = [['Orders to ship', data.ordersToShip], ['Open returns', data.returnsOpen], ['Low stock products', data.lowStock],
    ['Money in', rupees(data.moneyIn)], ['Money out', rupees(data.moneyOut)]]
  return (
    <>
      <h1 className="h3 mb-4">Dashboard</h1>
      {data.refundNeeded.length > 0 && (
        <div className="alert theme-warning mb-4">
          <div>Money to give back for: <strong>{data.refundNeeded.join(', ')}</strong>. The customer paid after the order was cancelled, or paid twice. Refund it from the Razorpay dashboard.</div>
        </div>)}
      <div className="row g-3">
        {boxes.map(([name, value]) => (
          <div className="col-12 sm:col-6 xl:col-4" key={name}><div className="card h-100"><div className="card-body">
            <div className="fg-3">{name}</div><div className="fs-2xl fw-bold">{value}</div>
          </div></div></div>))}
      </div>
    </>
  )
}

function Orders() {
  const { data, error } = useLoad('/admin/orders')
  if (error) return <ErrorBox text={error} />
  if (!data) return <Loading />
  return (
    <>
      <h1 className="h3 mb-4">Sales orders</h1>
      <Table heads={['Order', 'Date', 'Customer', 'Total', 'Payment', 'Status']}>
        {data.map(o => (
          <tr key={o.salesOrderId}>
            <td className="text-nowrap"><NavLink to={'/admin/orders/' + o.salesOrderId}>{o.orderNumber}</NavLink></td><td className="text-nowrap">{day(o.orderDate)}</td><td>{o.customerName}</td>
            <td className="text-nowrap">{rupees(o.totalAmount)}</td><td><Badge text={o.cashDue > 0 ? 'Cash due' : o.invoiceStatus} /></td><td><Badge text={o.status} /></td>
          </tr>))}
      </Table>
    </>
  )
}

const nextDelivery = { Pending: ['Shipped', 'Mark as shipped'], Shipped: ['OutForDelivery', 'Out for delivery'], OutForDelivery: ['Delivered', 'Mark as delivered'] }

function Order() {
  const { id } = useParams()
  const { data, error: loadError, reload } = useLoad('/admin/orders/' + id)
  const { busy, error, run } = useAction()
  if (loadError) return <ErrorBox text={loadError} />
  if (!data) return <Loading />

  const { order, delivery } = data
  const next = ['Confirmed', 'Shipped'].includes(order.status) && nextDelivery[delivery.status]
  const submit = e => {
    e.preventDefault()
    const v = formValues(e.currentTarget)
    run(async () => {
      await post(`/admin/orders/${id}/delivery`, { status: next[0], courierName: v.courierName || null, trackingNumber: v.trackingNumber || null, cashCollected: v.cash === 'on' })
      await reload()
    })
  }
  return (
    <>
      <h1 className="h3 mb-4">{order.orderNumber} <Badge text={order.status} /></h1>
      <ErrorBox text={error} />
      {next && (
        <form className="card mb-4" key={next[0]} onSubmit={submit}><div className="card-body d-flex flex-wrap gap-3 align-items-end">
          {next[0] === 'Shipped' && <>
            <Field label="Courier (optional)" name="courierName" maxLength="100" className="" />
            <Field label="Tracking number (optional)" name="trackingNumber" maxLength="50" className="" />
          </>}
          {next[0] === 'Delivered' && order.cashDue > 0 &&
            <label><input type="checkbox" name="cash" required /> Cash {rupees(order.cashDue)} collected</label>}
          <button className="btn btn-solid theme-primary" disabled={busy}>{next[1]}</button>
        </div></form>)}
      <OrderView data={data} />
    </>
  )
}

const nextReturn = {
  Requested: [['Approved', 'Approve'], ['Rejected', 'Reject']],
  Approved: [['PickedUp', 'Picked up']],
  PickedUp: [['Received', 'Received, good', true], ['Received', 'Received, damaged']],
  Received: [['Refunded', 'Refund']]
}

function Returns() {
  const { data, error: loadError, reload } = useLoad('/admin/returns')
  const { busy, error, run } = useAction()
  if (loadError) return <ErrorBox text={loadError} />
  if (!data) return <Loading />
  const step = (r, status, restock = false) => {
    if (status === 'Refunded' && !window.confirm(`Refund ${rupees(r.refundAmount)} to ${r.customerName}?`)) return
    run(async () => { await post('/admin/returns/' + r.returnId, { status, restock }); await reload() })
  }
  return (
    <>
      <h1 className="h3 mb-4">Returns</h1>
      <p>"Received, good" puts the product back in stock. "Received, damaged" does not.</p>
      <ErrorBox text={error} />
      <Table heads={['Return', 'Customer', 'Product', 'Reason', 'Refund', 'Status', '']}>
        {data.map(r => (
          <tr key={r.returnId}>
            <td className="text-nowrap">{r.returnNumber}</td><td>{r.customerName}</td><td>{r.quantity} x {r.productName}</td><td>{r.reason}</td><td className="text-nowrap">{rupees(r.refundAmount)}</td><td><Badge text={r.status} /></td>
            <td><div className="d-flex flex-wrap gap-2">{nextReturn[r.status]?.map(([status, label, restock]) =>
              <button key={label} className="btn btn-sm btn-outline theme-primary" disabled={busy} onClick={() => step(r, status, restock)}>{label}</button>)}</div></td>
          </tr>))}
      </Table>
    </>
  )
}

function SupplierSelect({ suppliers, ...rest }) {
  return (
    <div className="col-12 md:col-6">
      <label className="form-label" htmlFor="supplierId">Supplier</label>
      <select className="form-control" id="supplierId" name="supplierId" required {...rest}>
        <option value="">Choose</option>
        {suppliers?.map(s => <option key={s.SupplierID} value={s.SupplierID}>{s.SupplierName}</option>)}
      </select>
    </div>
  )
}

function Products() {
  const { data, error: loadError, reload } = useLoad('/admin/products')
  const { data: suppliers } = useLoad('/admin/records/suppliers')
  const [edit, setEdit] = useState(null)
  const { busy, error, run } = useAction()
  if (loadError) return <ErrorBox text={loadError} />
  if (!data || !suppliers) return <Loading />

  const submit = e => {
    e.preventDefault()
    const v = formValues(e.currentTarget)
    run(async () => {
      await post('/admin/products', {
        ...v, productId: edit.productId ?? 0, supplierId: Number(v.supplierId), costPrice: Number(v.costPrice), sellingPrice: Number(v.sellingPrice),
        gstPercent: Number(v.gstPercent), reorderLevel: Number(v.reorderLevel), isActive: v.isActive === 'on'
      })
      setEdit(null)
      await reload()
    })
  }
  const number = { type: 'number', min: 0, required: true, className: 'col-6 md:col-3' }
  return (
    <>
      <div className="d-flex justify-content-between mb-4"><h1 className="h3 mb-0">Products</h1><button className="btn btn-solid theme-primary" onClick={() => setEdit({ isActive: true, reorderLevel: 10 })}>Add product</button></div>
      <ErrorBox text={error} />
      {edit && (
        <form className="card mb-4" key={edit.productId ?? 'new'} onSubmit={submit}><div className="card-body"><div className="row g-3">
          <Field label="Name" name="productName" defaultValue={edit.productName} required maxLength="150" className="col-12 md:col-6" />
          <SupplierSelect suppliers={suppliers} defaultValue={edit.supplierId ?? ''} />
          <Field label="SKU" name="sku" defaultValue={edit.sku} required maxLength="30" className="col-12 md:col-4" />
          <Field label="Category" name="category" defaultValue={edit.category} required maxLength="80" className="col-12 md:col-4" />
          <Field label="HSN code" name="hsnCode" defaultValue={edit.hsnCode} maxLength="8" className="col-12 md:col-4" />
          <Field label="Description" name="description" defaultValue={edit.description} maxLength="500" />
          <Field label="Cost price" name="costPrice" defaultValue={edit.costPrice} step="0.01" {...number} />
          <Field label="Selling price" name="sellingPrice" defaultValue={edit.sellingPrice} step="0.01" {...number} />
          <Field label="GST %" name="gstPercent" defaultValue={edit.gstPercent} step="0.01" max="100" {...number} />
          <Field label="Reorder level" name="reorderLevel" defaultValue={edit.reorderLevel} {...number} />
          <label className="col-12"><input type="checkbox" name="isActive" defaultChecked={edit.isActive} /> Show in the shop</label>
          <div className="col-12 d-flex gap-2"><button className="btn btn-solid theme-primary" disabled={busy}>Save</button><button type="button" className="btn btn-outline theme-secondary" onClick={() => setEdit(null)}>Close</button></div>
        </div></div></form>)}
      <Table heads={['SKU', 'Name', 'Cost', 'Price', 'GST', 'Stock', '']}>
        {data.map(p => (
          <tr key={p.productId}>
            <td className="text-nowrap">{p.sku}</td><td>{p.productName} {!p.isActive && <span className="fg-3">(hidden)</span>}</td><td>{rupees(p.costPrice)}</td><td>{rupees(p.sellingPrice)}</td><td>{p.gstPercent}%</td>
            <td className={p.stockQuantity <= p.reorderLevel ? 'fg-danger fw-bold' : ''}>{p.stockQuantity}</td>
            <td><button className="btn btn-sm btn-outline theme-secondary" onClick={() => setEdit(p)}>Edit</button></td>
          </tr>))}
      </Table>
    </>
  )
}

function Purchases() {
  const { data, error: loadError, reload } = useLoad('/admin/purchases')
  const { data: products } = useLoad('/admin/products')
  const { data: suppliers } = useLoad('/admin/records/suppliers')
  const [supplier, setSupplier] = useState('')
  const { busy, error, run } = useAction()
  if (loadError) return <ErrorBox text={loadError} />
  if (!data || !products || !suppliers) return <Loading />

  const choices = products.filter(p => String(p.supplierId) === supplier)
  const submit = e => {
    e.preventDefault()
    const v = formValues(e.currentTarget)
    const items = choices.map(p => ({ productId: p.productId, quantity: Number(v['q' + p.productId]) })).filter(i => i.quantity > 0)
    run(async () => { await post('/admin/purchases', { supplierId: Number(supplier), items }); setSupplier(''); await reload() })
  }
  const pay = p => {
    const reference = window.prompt(`Record a payment of ${rupees(p.totalAmount - p.amountPaid)} to ${p.supplierName}.\nThis does not send money. Enter the bank reference number:`)
    if (reference) run(async () => { await post(`/admin/purchases/${p.purchaseOrderId}/pay`, { reference }); await reload() })
  }
  return (
    <>
      <h1 className="h3 mb-4">Purchase orders</h1>
      <ErrorBox text={error} />
      <form className="card mb-4" onSubmit={submit}><div className="card-body"><div className="row g-3 align-items-end">
        <SupplierSelect suppliers={suppliers} value={supplier} onChange={e => setSupplier(e.target.value)} />
        {choices.map(p => <Field key={p.productId} label={`${p.productName} (stock ${p.stockQuantity})`} name={'q' + p.productId} type="number" min="0" defaultValue="0" className="col-12 md:col-6" />)}
        {supplier && choices.length === 0 && <p>This supplier has no products.</p>}
        <div className="col-12"><button className="btn btn-solid theme-primary" disabled={busy || choices.length === 0}>Create purchase order</button></div>
      </div></div></form>
      <Table heads={['PO', 'Supplier', 'Date', 'Received', 'Total', 'Status', '']}>
        {data.map(p => (
          <tr key={p.purchaseOrderId}>
            <td className="text-nowrap">{p.poNumber}</td><td>{p.supplierName}</td><td className="text-nowrap">{day(p.orderDate)}</td><td>{p.received} of {p.ordered}</td><td className="text-nowrap">{rupees(p.totalAmount)}</td><td><Badge text={p.status} /></td>
            <td><div className="d-flex flex-wrap gap-2">
              {['Ordered', 'PartReceived'].includes(p.status) && <button className="btn btn-sm btn-outline theme-primary" disabled={busy}
                onClick={() => run(async () => { await post(`/admin/purchases/${p.purchaseOrderId}/receive`); await reload() })}>Receive all</button>}
              {p.amountPaid < p.totalAmount ? <button className="btn btn-sm btn-outline theme-secondary" disabled={busy} onClick={() => pay(p)}>Record payment</button> : <Badge text="Paid" />}
            </div></td>
          </tr>))}
      </Table>
    </>
  )
}

const show = (name, value) => {
  if (value === null) return '-'
  if (typeof value === 'boolean') return value ? 'Yes' : 'No'
  if (name.endsWith('Date')) return day(value)
  if (/Amount|AmountReceived|BalanceDue/.test(name)) return rupees(value)
  return name === 'Status' || name === 'Direction' ? <Badge text={value} /> : value
}

function Records() {
  const { table } = useParams()
  const { data, error } = useLoad('/admin/records/' + table)
  if (error) return <ErrorBox text={error} />
  if (!data) return <Loading />
  const names = Object.keys(data[0] ?? {})
  return (
    <>
      <h1 className="h3 mb-4 text-capitalize">{table}</h1>
      <p className="fg-3">Newest 200 rows.</p>
      <Table heads={names.map(n => n.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/(GST)(Amount)/, '$1 $2'))}>
        {data.map((row, i) => <tr key={i}>{names.map(n => <td key={n}>{show(n, row[n])}</td>)}</tr>)}
      </Table>
    </>
  )
}
