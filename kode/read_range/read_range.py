"""
For passive RFID, we modify it to solve for the maximum distance at which the
 tag receives enough power to activate:

 https://people.ece.uw.edu/nikitin_pavel/papers/RFID_2008.pdf
 https://www.jpier.org/issues/reader.html?pid=13051312

"""
import numpy as np

def dbm_to_watt(dbm):
    """Konverter dBm til Watt"""
    return 10 ** ((dbm - 30) / 10)

def db_to_linear(dbi):
    """Konverter dBi til lineær gain"""
    return 10 ** (dbi / 10)

def dbm_til_w(dbm):
    """Konverter dBm til Watt"""
    return 10 ** ((dbm - 30) / 10)

def wavelength(frequency):
    """Beregn bølgelængde (m) fra frekvens (Hz)"""
    speed_of_light = 2.99792458e8  # m/s
    return speed_of_light / frequency

def erp_to_eirp(erp):
    """Konverter ERP (W) til EIRP (W)"""
    return erp * 1.64  # EIRP = ERP * 1.64

def forward_link(lambda_, G_tag, tau, P_th, eirp=None , P_tx=None, G_tx=None):
    """
    Calculate the maximum distance at which the tag receives enough power to activate.

    Parameters:
    - lambda_: Wavelength (m)
    - eirp: Effective Isotropic Radiated Power (W)
    - P_tx: Reader transmit power (W)
    - G_tx: Reader antenna gain (linear)
    - G_tag: Tag antenna gain (linear)
    - tau: Tag power transmission coefficient (0 to 1)
    - P_th: Tag IC activation threshold (W)

    Returns:
    - Maximum distance (m) at which the tag receives enough power to activate
    """
    if eirp is not None:
        EIRP = eirp  # Use provided EIRP directly
    else:
        EIRP = P_tx * G_tx  # Effective Isotropic Radiated Power
    r_forward = (lambda_ / (4*np.pi)) * np.sqrt(EIRP * G_tag * tau / P_th)
    return r_forward

def return_link(lambda_, P_tx, G_tx, G_tag, K, P_sens):
    """
    Calculate the maximum distance at which the reader can receive a signal from the tag.

    Parameters:
    - lambda_: Wavelength (m)
    - P_tx: Reader transmit power (W)
    - G_tx: Reader antenna gain (linear)
    - G_tag: Tag antenna gain (linear)
    - K: K er modulationstabet. Typisk er det -6 dB, dvs. K = 0,25, når tagget skifter mellem matched og short.
    - P_sens: Reader receiver sensitivity (W)
    
    Returns:
    - Maximum distance (m) at which the reader can receive a signal from the tag
    """
    return (lambda_/(4*np.pi)) * (P_tx * G_tx**2 * G_tag**2 * K / P_sens) ** 0.25

def read_range(forward_link, return_link):
    """
    Calculate the maximum read range for a passive RFID system based on both forward and return link calculations.
    Returns the minimum of the two calculated ranges.

    Parameters:
    - forward_link: Maximum distance for the forward link (m)
    - return_link: Maximum distance for the return link (m)
    """
    return min(forward_link, return_link)

class RFIDTag:
    def __init__(self, G_tag, P_th, P_th_sr, tau, K):
        self.G_tag = G_tag  # Tag antenna gain (linear)
        self.P_th = P_th    # Tag IC activation threshold (W)
        self.P_th_sr = P_th_sr  # Increased threshold (Untraceable)
        self.tau = tau      # Tag power transmission coefficient (0 to 1)
        self.K = K        # K is the modulation loss

class RFIDReader:
    def __init__(self, eirp=None, P_tx=None, G_tx=None, P_sens=None):
        self.eirp = eirp  # Effective Isotropic Radiated Power (W)
        self.P_tx = P_tx  # Reader transmit power (W)
        self.G_tx = G_tx  # Reader antenna gain (linear)
        self.P_sens = P_sens  # Reader receiver sensitivity (W)
