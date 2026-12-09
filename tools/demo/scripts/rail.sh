# Film 1: rail reading at high magnification. Attention Is All You Need (Vaswani et al., 2017,
# arXiv:1706.03762), a single-column paper; tools/demo/fetch-paper.sh gets the PDF.
# Zoom is a parameter: the right magnification depends on the paper's column width (the committed
# rail screenshots use 575% on this paper). Calibrate ZOOM_NOTCHES with the shots below.
# Coordinates are for the 1920x1080 session at UI scale 1.33 (take a --shot-only picture to check).
DURATION=${RR_DEMO_DURATION:-42}
# 19 notches: fit is ~114% and each notch is x1.09 (Core's HandleZoom: 1 + delta*0.003, delta 30),
# so 19 lands near the screenshots' 575%. Verify with the zoomed shot's status bar.
ZOOM_NOTCHES=${ZOOM_NOTCHES:-19}

take() {
  pause 1.5
  step open;    shot fit; pause 1
  step zoom;    ptr_to 960 600 600; wheel up $ZOOM_NOTCHES; pause 2; shot zoomed   # wheel up zooms IN
  step lines;   key Down; pause 0.9; key Down; pause 0.9; shot lines
  step along;   hold Right 1800; pause 0.8; shot along
  step auto;    key p; pause 12; shot auto
  step focus;   key f; pause 1.5; shot focus
  pause 2
  step end
}
