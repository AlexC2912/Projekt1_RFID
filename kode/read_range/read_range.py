"""
For passive RFID, we modify it to solve for the maximum distance at which the
 tag receives enough power to activate:
https://hubble.com/community/guides/how-to-calculate-uhf-rfid-read-range/
"""
import numpy as np

def dbm_to_watt(dbm):
    """Konverter dBm til Watt"""
    return 10 ** ((dbm - 30) / 10)

def dbi_to_linear(dbi):
    """Konverter dBi til lineær gain"""
    return 10 ** (dbi / 10)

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
    def __init__(self, G_tag, P_th, P_th_untraceable, tau):
        self.G_tag = G_tag  # Tag antenna gain (linear)
        self.P_th = P_th    # Tag IC activation threshold (W)
        self.P_th_untraceable = P_th_untraceable  # Increased threshold (Untraceable)
        self.tau = tau      # Tag power transmission coefficient (0 to 1)

class RFIDReader:
    def __init__(self, eirp=None, P_tx=None, G_tx=None, K=None, P_sens=None):
        self.eirp = eirp  # Effective Isotropic Radiated Power (W)
        self.P_tx = P_tx  # Reader transmit power (W)
        self.G_tx = G_tx  # Reader antenna gain (linear)
        self.K = K        # K is the modulation loss
        self.P_sens = P_sens  # Reader receiver sensitivity (W)

def aau_system():
    """
    Calculate the maximum read range for a passive RFID system based on both forward and return link calculations.

    Parameters:
    - reader: An instance of the RFIDReader class
    - tag: An instance of the RFIDTag class
    - frequency: Operating frequency (Hz)
    """
    # --- 1. PARAMETRE FOR FREKVENSBÅND (EU) ---
    frequency_eu_lowerband = 865.7e6 # MHz
    wavelength_eu_lowerband = wavelength(frequency_eu_lowerband)  # m

    # --- 2. PARAMETRE FOR LÆSER (R200 UHF) ---
    reader = RFIDReader(eirp=dbm_to_watt(31), P_tx=dbm_to_watt(26), 
                        G_tx=dbi_to_linear(5), K=dbi_to_linear(-6), 
                        P_sens=dbm_to_watt(-85))  # Reader transmit power (W) and antenna gain (dBi)
    
    # --- 3. PARAMETRE FOR TAGGET (NXP UCODE8 UHF EPC Gen2v2) ---
    tag = RFIDTag(G_tag=dbi_to_linear(1), P_th=dbm_to_watt(-22.9), P_th_untraceable=dbm_to_watt(+1.0), tau=1.0)  # Tag parameters


    r_forward = forward_link(lambda_=wavelength_eu_lowerband, eirp=reader.eirp, 
                             G_tag=tag.G_tag, tau=tag.tau, P_th=tag.P_th)
    r_return = return_link(lambda_=wavelength_eu_lowerband, P_tx=reader.P_tx, 
                           G_tx=reader.G_tx, G_tag=tag.G_tag, K=reader.K, P_sens=reader.P_sens)
    r_max = read_range(r_forward, r_return)

    r_forward_untraceable = forward_link(lambda_=wavelength_eu_lowerband, 
                                         eirp=reader.eirp, G_tag=tag.G_tag, 
                                         tau=tag.tau, P_th=tag.P_th_untraceable)
    r_return_untraceable = return_link(lambda_=wavelength_eu_lowerband, 
                                       P_tx=reader.P_tx, G_tx=reader.G_tx, 
                                       G_tag=tag.G_tag, K=reader.K, P_sens=reader.P_sens)
    r_max_untraceable = read_range(r_forward_untraceable, r_return_untraceable)
    return r_forward, r_return, r_max, r_forward_untraceable, r_return_untraceable, r_max_untraceable

def lyngsoe_system():
    """
    Calculate the maximum read range for a passive RFID system based on both forward and return link calculations.

    Parameters:
    - reader: An instance of the RFIDReader class
    - tag: An instance of the RFIDTag class
    - frequency: Operating frequency (Hz)
    """
    # --- 1. PARAMETRE FOR FREKVENSBÅND (EU) ---
    frequency_eu_lowerband = 865.7e6 # MHz
    wavelength_eu_lowerband = wavelength(frequency_eu_lowerband)  # m
    
    # --- 2. PARAMETRE FOR LÆSER (R200 UHF) ---
    reader = RFIDReader(eirp=dbm_to_watt(29 + 6), P_tx=dbm_to_watt(27.7), 
                        G_tx=dbi_to_linear(6), K=dbi_to_linear(-6), 
                        P_sens=dbm_to_watt(-88))  # Reader transmit power (W) and antenna gain (dBi)
    
    # --- 3. PARAMETRE FOR TAGGET (NXP UCODE8 UHF EPC Gen2v2) ---
    tag = RFIDTag(G_tag=dbi_to_linear(2), P_th=dbm_to_watt(-25.5), P_th_untraceable=dbm_to_watt(-5.5), tau=1.0)  # Tag parameters


    r_forward = forward_link(lambda_=wavelength_eu_lowerband, eirp=reader.eirp, 
                             G_tag=tag.G_tag, tau=tag.tau, P_th=tag.P_th)
    r_return = return_link(lambda_=wavelength_eu_lowerband, P_tx=reader.P_tx, 
                           G_tx=reader.G_tx, G_tag=tag.G_tag, K=reader.K, P_sens=reader.P_sens)
    r_max = read_range(r_forward, r_return)

    r_forward_untraceable = forward_link(lambda_=wavelength_eu_lowerband, 
                                         eirp=reader.eirp, G_tag=tag.G_tag, 
                                         tau=tag.tau, P_th=tag.P_th_untraceable)
    r_return_untraceable = return_link(lambda_=wavelength_eu_lowerband, 
                                       P_tx=reader.P_tx, G_tx=reader.G_tx, 
                                       G_tag=tag.G_tag, K=reader.K, P_sens=reader.P_sens)
    r_max_untraceable = read_range(r_forward_untraceable, r_return_untraceable)
    return r_forward, r_return, r_max, r_forward_untraceable, r_return_untraceable, r_max_untraceable

def main():
    r_forward, r_return, r_max, r_forward_untraceable, r_return_untraceable, r_max_untraceable = aau_system()
    print(f"AAU System:")
    print(f"Forward link distance: {r_forward:.2f} m")
    print(f"Return link distance: {r_return:.2f} m")
    print(f"Maximum read range: {r_max:.2f} m\n")
    print(f"Untraceable forward link distance: {r_forward_untraceable:.2f} m")
    print(f"Untraceable return link distance: {r_return_untraceable:.2f} m")
    print(f"Untraceable maximum read range: {r_max_untraceable:.2f} m")

    r_forward, r_return, r_max, r_forward_untraceable, r_return_untraceable, r_max_untraceable = lyngsoe_system()
    print(f"\nLyngsoe System:")
    print(f"Forward link distance: {r_forward:.2f} m")
    print(f"Return link distance: {r_return:.2f} m")
    print(f"Maximum read range: {r_max:.2f} m\n")
    print(f"Untraceable forward link distance: {r_forward_untraceable:.2f} m")
    print(f"Untraceable return link distance: {r_return_untraceable:.2f} m")
    print(f"Untraceable maximum read range: {r_max_untraceable:.2f} m")

if __name__ == "__main__":
    main()

# --- 1. PARAMETRE FOR FREKVENSBÅND (EU) ---
#    frequency_eu_higherband = 916.3e6 # MHz
#    wavelength_eu_higherband = wavelength(frequency_eu_higherband)  # m