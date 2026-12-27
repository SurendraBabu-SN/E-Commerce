// All calls to the .NET API go through this file
async function call(path, body) {
  let response
  try {
    response = await fetch('/api' + path, body === undefined ? {} : {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body)
    })
  } catch {
    throw new Error('Cannot reach the server. Please try again.')
  }
  const text = await response.text()
  let data = null
  try { data = text ? JSON.parse(text) : null } catch { /* not JSON */ }
  if (response.ok) return data

  const messages = { 401: 'Please log in.', 403: 'You do not have permission.', 429: 'Too many tries. Wait one minute.' }
  const error = new Error(data?.message || messages[response.status] || (response.status === 400 ? 'Please check the form.' : 'The server has a problem. Please try again.'))
  error.status = response.status
  throw error
}

export const get = path => call(path)
export const post = (path, body = {}) => call(path, body)

export const rupees = n => '₹' + Number(n).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
export const day = d => d ? new Date(d).toLocaleDateString('en-IN', { day: 'numeric', month: 'short', year: 'numeric' }) : '-'

export const methods = [
  { id: 'Cash', name: 'Cash on delivery', icon: 'bi-cash-coin', note: 'Pay when the order reaches you' },
  { id: 'CreditCard', name: 'Credit card', icon: 'bi-credit-card', note: 'Visa, Mastercard, RuPay' },
  { id: 'DebitCard', name: 'Debit card', icon: 'bi-credit-card-2-front', note: 'Visa, Mastercard, RuPay' },
  { id: 'NetBanking', name: 'Net banking', icon: 'bi-bank', note: 'Pay from your bank website' },
  { id: 'UPI', name: 'BHIM UPI', icon: 'bi-phone', note: 'BHIM or any other UPI app' }
]
export const methodName = id => methods.find(m => m.id === id)?.name ?? id

export const states = ['Andaman and Nicobar Islands', 'Andhra Pradesh', 'Arunachal Pradesh', 'Assam', 'Bihar', 'Chandigarh', 'Chhattisgarh',
  'Dadra and Nagar Haveli and Daman and Diu', 'Delhi', 'Goa', 'Gujarat', 'Haryana', 'Himachal Pradesh', 'Jammu and Kashmir', 'Jharkhand',
  'Karnataka', 'Kerala', 'Ladakh', 'Lakshadweep', 'Madhya Pradesh', 'Maharashtra', 'Manipur', 'Meghalaya', 'Mizoram', 'Nagaland', 'Odisha',
  'Puducherry', 'Punjab', 'Rajasthan', 'Sikkim', 'Tamil Nadu', 'Telangana', 'Tripura', 'Uttar Pradesh', 'Uttarakhand', 'West Bengal']
