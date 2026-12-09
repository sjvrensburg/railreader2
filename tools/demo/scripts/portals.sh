# Film 3: portals. Attention Is All You Need (Vaswani et al., 2017, arXiv:1706.03762).
#
# A practised reader with the Portals pane open (View > Side Panel > Portals, widened) turns to
# Section 3, aims at the paragraph under Figure 1 and zooms in to rail-read it. The figure is above,
# off screen at rail zoom; when the rail reaches the line that cites "Figure 1", the pane pins the
# figure by itself (auto-pin, on by default). The reader pops it out into its own window, which
# stands over the pane's place beside the text (openbox-rc.xml), and lets auto-scroll carry on: the
# figure stays in view.
#
# Coordinates: 1920x1080, UI scale 1.75. The pane opens 220 wide with its splitter at x=222; it is
# widened to 520. After a drag the splitter keeps keyboard focus (arrow keys would move it), so a
# click on the grey beside the page hands focus back to the document. Page 3 at fit: the first line
# under Figure 1 starts at about (997, 611). 26 notches (x1.09 each, 114% -> ~1070%, as in the rail
# film) at ZOOM_AT put the line's start near the left of the view.
DURATION=${RR_DEMO_DURATION:-57}
# This take's UI is smaller than the other films' (2.25): at 2.25 the Portals pane's "Pop out" button
# is cut off. run-take.sh sources the script before it writes config.json, so this default applies.
RR_DEMO_UI_SCALE=${RR_DEMO_UI_SCALE:-1.75}
ZOOM_NOTCHES=${ZOOM_NOTCHES:-26}
ZOOM_AT=${ZOOM_AT:-"1047 613"}
POPOUT=${POPOUT:-"430 412"}

take() {
  pause 1.5
  step open;    shot fit
  step pane;    click_at 174 16 900; pause 0.6; ptr_to 206 321 500; pause 0.5
                ptr_to 470 325 300; ptr_to 508 531 400; pause 0.3; click; pause 1
                drag 222 700 520 700 900; pause 0.5; click_at 680 900 500; pause 0.6
  step turn;    key Next; pause 0.7; key Next; pause 1.5; shot page3
  step zoom;    ptr_to $ZOOM_AT 900; pause 0.5; zoom_wheel up $ZOOM_NOTCHES 1700; pause 0.8; shot zoomed
  step park;    ptr_to 1840 1000 900; pause 0.8
  step read;    hold Right ${READ_MS:-14500}; pause 2; shot pinned
  step popout;  ptr_to $POPOUT 900; pause 0.4; click; pause 1.5; shot popout
                ptr_to 1840 1000 900; pause 0.5
  step auto;    key p; pause 11; shot auto
  step stop;    key p; pause 2
  step end
}
