import { useEffect } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import MainLayout from './layouts/MainLayout';
import { RequireAdmin, RequireAuth } from './components/ProtectedRoute';
import HomePage from './pages/HomePage';
import OrganisationsPage from './pages/OrganisationsPage';
import OrganisationDetailsPage from './pages/OrganisationDetailsPage';
import MyOrganisationsPage from './pages/MyOrganisationsPage';
import JoinedOrganisationsPage from './pages/JoinedOrganisationsPage';
import PaymentsPage from './pages/PaymentsPage';
import AdminPage from './pages/AdminPage';
import AccountPage from './pages/AccountPage';
import MfaPage from './pages/MfaPage';
import DeleteAccountPage from './pages/DeleteAccountPage';
import AccountDeletedPage from './pages/AccountDeletedPage';
import GooglePage from './pages/GooglePage';
import GoogleReturnPage from './pages/GoogleReturnPage';
import AccountsWithoutMfaPage from './pages/AccountsWithoutMfaPage';
import { apiClient } from './api/client';
import axios from 'axios';

function App() {
  useEffect(() => {
    const clear = () => {
      localStorage.removeItem('username');
      localStorage.removeItem('role');
    };
    apiClient
      .get('/api/Auth/me')
      .then((response) => {
        const { username, role } = response.data;
        if (username && role) {
          localStorage.setItem('username', username);
          localStorage.setItem('role', role);
        } else {
          clear();
        }
        window.dispatchEvent(new Event('auth:changed'));
      })
      .catch((error) =>{
        if (axios.isAxiosError(error) && error.response?.status === 401) {
        clear();
        window.dispatchEvent(new Event('auth:changed'));
        }
      })
  }, []);
  
  return (
    <BrowserRouter>
      <Routes>
        <Route element={<MainLayout />}>
          <Route path="/" element={<HomePage />} />
          <Route path="/auth/google" element={<GoogleReturnPage />} />
          <Route path="/account/deleted" element={<AccountDeletedPage />} />
          <Route path="/organisations" element={<OrganisationsPage />} />
          <Route path="/organisations/:id" element={<OrganisationDetailsPage />} />
          {/* The old address, kept for saved links. */}
          <Route path="/organisations/:id/workspace" element={<Navigate to=".." relative="path" replace />} />

          <Route element={<RequireAuth />}>
            <Route path="/my-organisations" element={<MyOrganisationsPage />} />
            <Route path="/joined-organisations" element={<JoinedOrganisationsPage />} />
            <Route path="/payments" element={<PaymentsPage />} />
            <Route path="/account" element={<AccountPage />} />
            <Route path="/account/mfa" element={<MfaPage />} />
            <Route path="/account/google" element={<GooglePage />} />
            <Route path="/account/delete" element={<DeleteAccountPage />} />
          </Route>

          <Route element={<RequireAdmin />}>
            <Route path="/admin" element={<AdminPage />} />
            <Route path="/admin/mfa" element={<AccountsWithoutMfaPage />} />
          </Route>
        </Route>
      </Routes>
    </BrowserRouter>
  );
}

export default App;