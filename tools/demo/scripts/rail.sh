# Film 1: rail reading at high magnification. Attention Is All You Need (Vaswani et al., 2017,
# arXiv:1706.03762), a single-column paper; tools/demo/fetch-paper.sh gets the PDF.
#
# Choreographed as a practised reader would use the app, not as a feature tour:
#   - point at where reading starts (the first words of the abstract) and zoom in THERE, so the text
#     grows around the pointer and the rail engages on that line with only a small settle, instead
#     of zooming into the margin and having the rail yank the view sideways;
#   - take the hand off the mouse (the pointer goes to the edge, out of the text);
#   - read with the keyboard: hold Right to glide along a line; held at the line end, the rail turns
#     to the next line by itself (Core's 400 ms edge hold), which is the "carriage return";
#   - hand the reading over to auto-scroll (P), and turn on line focus (F) while it runs;
#   - try each colour effect (C) on the moving text, then back to normal.
#
# Coordinates are for the 1920x1080 session at UI scale 2.25, fit zoom 114% (take a --shot-only
# picture to check). ZOOM_AT is chosen so the zoom fixes a point just inside the first word: the
# line start then lands near the left edge at rail zoom. Each notch is x1.09 (Core's HandleZoom:
# 1 + delta*0.003, delta 30): 26 notches from 114% is about 1070%.
DURATION=${RR_DEMO_DURATION:-58}
ZOOM_NOTCHES=${ZOOM_NOTCHES:-26}
ZOOM_AT=${ZOOM_AT:-"850 591"}

take() {
  pause 1.5
  step open;    shot fit
  step aim;     ptr_to 1000 560 900; pause 0.4; ptr_to $ZOOM_AT 700; pause 0.6
  step zoom;    zoom_wheel up $ZOOM_NOTCHES ${ZOOM_MS:-1800}; pause 0.8; shot zoomed
  step park;    ptr_to 1840 1000 900; pause 1.2
  step read;    hold Right ${READ_MS:-9700}; shot read
  step auto;    key p; pause 10; shot auto
  step focus;   key f; pause 6; shot focus
  # Colour effects (C cycles through the four effects, then back to normal),
  # each held long enough to read a few words in it, while auto-scroll keeps going.
  step colours; for n in 1 2 3 4; do key c; pause 2.8; shot "colour-$n"; done
                key c; pause 2
  step stop;    key p; pause 2
  step end
}
