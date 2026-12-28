import axios from "axios";
import { resetMfaSetup, setMfaSetupState } from "../lib/mfaSetup";

export const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL || '',
  withCredentials: true,
});

apiClient.interceptors.response.use(
  (response) => response,
  (error) => {
    if (axios.isAxiosError(error) && error.response?.status === 401 && localStorage.getItem("username")) {
      localStorage.removeItem("username");
      localStorage.removeItem("role");
      resetMfaSetup();
      window.dispatchEvent(new Event('auth:changed'));
    }
    // The user has become an owner or administrator in an open session, for example.
    if (axios.isAxiosError(error) && error.response?.status === 403 && error.response.data?.code === "MfaSetupRequired") {
      setMfaSetupState("required");
    }
    return Promise.reject(error);
  },
);