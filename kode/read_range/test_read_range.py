import numpy as np
from read_range import dbm_to_watt, db_to_linear, forward_link, return_link, wavelength

def test_dbm_to_watt():
    assert np.isclose(dbm_to_watt(0), 1e-3, rtol=1e-9)  # 0 dBm = 1 mW
    assert np.isclose(dbm_to_watt(30), 1, rtol=1e-9)   # 30 dBm = 1 W
    assert np.isclose(dbm_to_watt(-30), 1e-6, rtol=1e-9) # -30 dBm = 1 µW

def test_hubble():
    # Test values based on the Hubble guide
    wavelength = 0.328 # wavelength in meters (for 915 MHz)
    P_tx = 2 # reader transmit power (watts)
    G_tx = 2 # reader antenna gain (linear, not dBi)
    G_tag = 1.41 # tag antenna gain (linear)
    P_th = 10e-6 # tag IC activation threshold (watts)
    tau = 0.7 # tag power transmission coefficient (0 to 1)

    r_forward_expected = forward_link(lambda_=wavelength, P_tx=P_tx, G_tx=G_tx, G_tag=G_tag, tau=tau, P_th=P_th)
    print(r_forward_expected)
    assert np.isclose(r_forward_expected, 16.4, rtol=1e-2)

def test_google_ai():
    # Test values based on the Google AI guide
    wavelength = 0.346 # wavelength in meters (for 868 MHz)
    P_tx = 0.82 # reader transmit power (watts)
    G_tx = 4 # reader antenna gain (linear, not dBi)
    G_tag = 1.64 # tag antenna gain (linear)
    P_th = dbm_to_watt(-20) # tag IC activation threshold (watts)
    tau = 1.0 # tag power transmission coefficient (0 to 1)

    K = 0.25 # modulation loss (linear)
    P_sens = dbm_to_watt(-85) # reader receiver sensitivity (watts)

    r_forward_expected = forward_link(lambda_=wavelength, P_tx=P_tx, G_tx=G_tx, G_tag=G_tag, tau=tau, P_th=P_th)
    print(r_forward_expected)
    print(dbm_to_watt(-85))
    print(db_to_linear(5))
    print(db_to_linear(-6))
    assert np.isclose(r_forward_expected, 20.2, rtol=1e-2)

def test_nikitin_rao():
    frekvens = 915.0e6 # MHz
    EIRP = 4
    P_th = dbm_to_watt(-12)
    G_tag = db_to_linear(2)
    tau = 1

    r_forward_expected = forward_link(lambda_=wavelength(frekvens), eirp=EIRP, P_th=P_th, G_tag=G_tag, tau=tau)
    print(r_forward_expected)
    assert np.isclose(r_forward_expected, 8.23, rtol=1e-2)

if __name__ == '__main__':
    test_dbm_to_watt()
    #test_dbi_to_linear()
    test_hubble()
    test_google_ai()
    test_nikitin_rao()
    print('Alle test bestået')
