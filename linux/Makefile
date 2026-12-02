MCS ?= mcs
MONO ?= mono
PREFIX ?= /usr/local
DESTDIR ?=
TARGET = bin/Project127.Linux.exe
TEST_TARGET = bin/Project127.Linux.Tests.exe
STARTER = bin/project127
MANIFEST = ../Installer/DownloadManager.xml
EXAMPLE_NOTE = ../Installer/Info/EpsilonPercent\ Example\ NoteFile.txt
SOURCES = $(wildcard *.cs) ../Overlay/DynamicText.cs
REFERENCES = -r:System.Windows.Forms -r:System.Drawing -r:System.Xml.Linq -r:System.Net.Http \
	-r:System.IO.Compression -r:System.IO.Compression.FileSystem
COMPILER_FLAGS = -langversion:7.2 -optimize+ -warnaserror $(REFERENCES) \
	-resource:$(MANIFEST),DownloadManager.xml -resource:$(EXAMPLE_NOTE),ExampleNote.txt

.PHONY: all run test test-desktop install clean
all: $(TARGET) $(STARTER)

$(TARGET): $(SOURCES) $(MANIFEST) $(EXAMPLE_NOTE) Makefile
	mkdir -p bin
	$(MCS) $(COMPILER_FLAGS) -out:$@ $(SOURCES)

$(STARTER): project127.sh
	mkdir -p bin
	install -m 755 $< $@

$(TEST_TARGET): $(SOURCES) $(MANIFEST) $(EXAMPLE_NOTE) Makefile tests/Integration.cs
	mkdir -p bin
	$(MCS) $(COMPILER_FLAGS) -out:$@ -main:Project127.Linux.Tests.Integration $(SOURCES) tests/Integration.cs

test: $(TARGET) $(TEST_TARGET)
	$(MONO) $(TEST_TARGET)

test-desktop: all
	@stage=$$(mktemp -d) && \
	trap 'rm -rf "$$stage"' EXIT && \
	$(MAKE) install PREFIX=/usr DESTDIR="$$stage" && \
	desktop-file-validate "$$stage/usr/share/applications/project127.desktop" && \
	xvfb-run -a sh tests/desktop-smoke.sh "$$stage"

run: all
	$(MONO) $(TARGET)

install: all
	install -Dm644 "$(TARGET)" "$(DESTDIR)$(PREFIX)/lib/project127/Project127.Linux.exe"
	install -Dm755 "$(STARTER)" "$(DESTDIR)$(PREFIX)/lib/project127/project127"
	install -d "$(DESTDIR)$(PREFIX)/bin"
	ln -sfn ../lib/project127/project127 "$(DESTDIR)$(PREFIX)/bin/project127"
	install -Dm644 project127.desktop "$(DESTDIR)$(PREFIX)/share/applications/project127.desktop"
	install -Dm644 ../Artwork/icon.png "$(DESTDIR)$(PREFIX)/share/icons/hicolor/512x512/apps/project127.png"

clean:
	rm -f $(TARGET) $(TEST_TARGET) $(STARTER)
