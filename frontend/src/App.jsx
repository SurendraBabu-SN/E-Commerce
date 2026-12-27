import { Link, NavLink, Navigate, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { useShop } from './shop.jsx'
import { Loading } from './ui.jsx'
import Home from './pages/Home.jsx'
import Cart from './pages/Cart.jsx'
import Checkout from './pages/Checkout.jsx'
import Pay from './pages/Pay.jsx'
import { Login, Register } from './pages/Account.jsx'
import { OrderPage, OrdersPage } from './pages/Orders.jsx'
import Admin from './admin/Admin.jsx'

function Private({ children, staff }) {
  const { user, isStaff } = useShop()
  const location = useLocation()
  if (user === undefined) return <Loading />
  if (!user) return <Navigate to="/login" state={{ from: location.pathname }} replace />
  return staff && !isStaff ? <Navigate to="/" replace /> : children
}

export default function App() {
  const { user, cart, logout, isStaff } = useShop()
  const navigate = useNavigate()
  const count = cart.reduce((sum, l) => sum + l.quantity, 0)

  return (
    <>
      <header className="top-bar">
        <div className="container d-flex flex-wrap align-items-center gap-4 py-3">
          <Link to="/" className="fs-lg fw-bold me-auto"><i className="bi bi-bag-check" /> My Shop</Link>
          {isStaff && <NavLink to="/admin">Admin</NavLink>}
          {user && !isStaff && <NavLink to="/orders">My orders</NavLink>}
          {!isStaff && <NavLink to="/cart"><i className="bi bi-cart3" /> Cart ({count})</NavLink>}
          {user
            ? <button className="btn btn-sm btn-outline theme-secondary" onClick={() => logout().then(() => navigate('/'))}>Log out {user.fullName}</button>
            : user === null && <NavLink to="/login">Log in</NavLink>}
        </div>
      </header>
      <main className="container py-5">
        <Routes>
          <Route path="/" element={<Home />} />
          <Route path="/cart" element={<Cart />} />
          <Route path="/login" element={<Login />} />
          <Route path="/register" element={<Register />} />
          <Route path="/checkout" element={<Private><Checkout /></Private>} />
          <Route path="/pay/:id" element={<Private><Pay /></Private>} />
          <Route path="/orders" element={<Private><OrdersPage /></Private>} />
          <Route path="/orders/:id" element={<Private><OrderPage /></Private>} />
          <Route path="/admin/*" element={<Private staff><Admin /></Private>} />
          <Route path="*" element={<p>Page not found. <Link to="/">Go to the shop</Link></p>} />
        </Routes>
      </main>
    </>
  )
}
